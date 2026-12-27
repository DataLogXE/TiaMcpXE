// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Rejects tool calls with argument names the operation does not document: a misspelled name such
    /// as compile instead of compileAfter was ignored silently and changed the outcome. The error names the unknown
    /// argument, the closest valid name and every valid argument, so the caller can fix the call in one step.
    /// </summary>
    public static class McpArgumentValidator
    {
        /// <summary>
        /// Null when every argument is documented on <paramref name="operation"/>; otherwise the INVALID_ARGUMENT error.
        /// <paramref name="arguments"/> must no longer contain operation, objectKind and waitMs.
        /// </summary>
        public static TiaMcpException CheckUnknownArguments(string toolName, McpToolOperation operation, IEnumerable<string> arguments)
        {
            var valid = operation.Parameters.Select(p => p.Name).ToArray();
            var unknown = (arguments ?? Enumerable.Empty<string>())
                .Where(a => !valid.Contains(a, StringComparer.Ordinal))
                .ToArray();
            if (unknown.Length == 0)
            {
                return null;
            }

            var label = toolName + "(" + operation.Operation + (operation.ObjectKind == null ? string.Empty : ", " + operation.ObjectKind) + ")";
            var rows = unknown
                .Select(u => new { argument = u, didYouMean = Suggest(u, valid), note = DescribeArgumentNote(toolName, operation.Operation, u) })
                .ToArray();
            var parts = rows.Select(r => "'" + r.argument + "'" + (r.didYouMean == null ? string.Empty : " (did you mean '" + r.didYouMean + "'?)"));
            var notes = rows.Where(r => r.note != null).Select(r => " " + r.note);
            var message = label + ": " + (unknown.Length == 1 ? "argument " : "arguments ") + string.Join(", ", parts)
                + (unknown.Length == 1 ? " is not a parameter" : " are not parameters") + " of this operation. "
                + "The call was rejected and nothing was changed." + string.Concat(notes);
            var hint = "Repeat the call with the documented names only. Valid arguments: "
                + (valid.Length == 0 ? "none besides operation" : string.Join(", ", valid))
                + (operation.Required.Length == 0 ? string.Empty : " (required: " + string.Join(", ", operation.Required) + ")")
                + ". Full docs: " + toolName + " with operation help and topic=" + operation.Operation + ".";
            return new TiaMcpException(
                McpErrorCodes.InvalidArgument,
                message,
                hint,
                details: new { unknownArguments = rows, validArguments = valid, required = operation.Required });
        }

        /// <summary>
        /// Required arguments whose empty or blank value is a value of its own: value "" clears a string property, e.g.
        /// the tag name in a faceplate interface property (bug report FaceplateInterface). Only a missing
        /// key counts as missing for these. partPath "" is the root object of the part operations.
        /// </summary>
        private static readonly HashSet<string> EmptyValueArguments = new HashSet<string>(StringComparer.Ordinal) { "value", "partPath" };

        /// <summary>
        /// Null when every required argument of <paramref name="operation"/> has a non-blank value (or, for
        /// <see cref="EmptyValueArguments"/>, is present); otherwise the INVALID_ARGUMENT error in the same shape as
        /// <see cref="CheckUnknownArguments"/>. Checked before the bridge is called so a missing name is reported in the
        /// tool's terms instead of the bridge method's.
        /// </summary>
        public static TiaMcpException CheckMissingRequiredArguments(
            string toolName,
            McpToolOperation operation,
            IReadOnlyDictionary<string, string> arguments)
        {
            var missing = operation.Required
                .Where(r => arguments == null || !arguments.TryGetValue(r, out var value)
                    || (value == null || (string.IsNullOrWhiteSpace(value) && !EmptyValueArguments.Contains(r))))
                .ToArray();
            if (missing.Length == 0)
            {
                return null;
            }

            var label = toolName + "(" + operation.Operation + (operation.ObjectKind == null ? string.Empty : ", " + operation.ObjectKind) + ")";
            var described = missing.Select(m =>
            {
                var description = operation.Parameters.FirstOrDefault(p => string.Equals(p.Name, m, StringComparison.Ordinal))?.Description;
                return "'" + m + "'" + (string.IsNullOrWhiteSpace(description) ? string.Empty : " (" + FirstSentence(description).TrimEnd('.') + ")");
            });
            var misplaced = missing
                .SelectMany(m => MisplacedArguments.Where(x => x.Missing == m && arguments != null && arguments.ContainsKey(x.Given)))
                .Select(x => " " + x.Note);
            var message = label + ": required " + (missing.Length == 1 ? "argument " : "arguments ")
                + string.Join(", ", described) + (missing.Length == 1 ? " is" : " are") + " missing. "
                + "The call was rejected and nothing was changed." + string.Concat(misplaced);
            var hint = "Repeat the call with " + string.Join(", ", missing) + " (required: " + string.Join(", ", operation.Required)
                + "). Full docs: " + toolName + " with operation help and topic=" + operation.Operation + ".";
            return new TiaMcpException(
                McpErrorCodes.InvalidArgument,
                message,
                hint,
                details: new { missingArguments = missing, required = operation.Required });
        }

        /// <summary>
        /// Names models use for a documented parameter (seen in live tests): the first one the operation documents is
        /// suggested before any spelling match. waitMs is valid on every operation, so it is suggested unconditionally.
        /// </summary>
        private static readonly Dictionary<string, string[]> Synonyms = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase)
        {
            ["item"] = new[] { "name", "itemName" },
            ["itemName"] = new[] { "name" },
            ["attribute"] = new[] { "propertyName", "attributeName", "attributes" },
            ["property"] = new[] { "propertyName", "attribute" },
            ["tag"] = new[] { "tagName" },
            ["screen"] = new[] { "screenName" },
            ["deviceName"] = new[] { "device" },
            ["station"] = new[] { "device" },
            ["project"] = new[] { "path" },
            ["projectPath"] = new[] { "path" },
            ["typeIdentifier"] = new[] { "deviceType", "typeIdentifier" },
            ["orderNumber"] = new[] { "deviceType", "typeIdentifier" },
            ["blockName"] = new[] { "name" },
            ["limit"] = new[] { "threshold" },
            ["thresholdValue"] = new[] { "threshold" },
            ["colorAbove"] = new[] { "valueAbove" },
            ["colorBelow"] = new[] { "valueBelow" },
            ["colorOn"] = new[] { "colorTrue" },
            ["colorOff"] = new[] { "colorFalse" },
            ["ranges"] = new[] { "rangeEntries" },
            ["mapping"] = new[] { "rangeEntries" },
            // Live test (pump): tagCreate with tagTable for the table, systemDiagnosticsExport with exportDir.
            ["tagTable"] = new[] { "name" },
            ["tagTableName"] = new[] { "name", "tagTable" },
            ["exportDir"] = new[] { "targetPath", "exportDir" },
            ["exportDirectory"] = new[] { "exportDir", "targetPath" },
            ["targetDir"] = new[] { "targetPath", "targetDirectory", "exportDir" },
            ["timeout"] = new[] { McpToolRegistry.WaitKey },
            ["timeoutMs"] = new[] { McpToolRegistry.WaitKey },
            ["wait"] = new[] { McpToolRegistry.WaitKey }
        };

        /// <summary>
        /// Arguments of one operation that mean something the operation does differently (live test pump),
        /// keyed tool/operation/argument; the note says what to do instead.
        /// </summary>
        private static readonly Dictionary<string, string> ArgumentNotes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["TiaInstance/acquire/processId"] = "acquire chooses a free instance itself; to bind a specific process call "
                + "TiaInstance(attach) with processId.",
            ["TiaHmiUnified/itemEventCreate/itemType"] = "itemType is not needed: the event handler is created on the existing "
                + "item named by name (omit name for an event of the screen).",
            ["TiaPlcSoftware/tagCreate/tagTable"] = "The tag table is the name argument of TiaPlcSoftware(tagCreate, tagTable); "
                + "the tag itself is tagName."
        };

        /// <summary>
        /// Argument names of one operation that sibling operations use for the same thing, keyed tool/operation/argument
        /// with the documented name as value (nearly every screen operation takes screenName, scriptSearch takes
        /// names). Only where the meaning is the same, so the call is not rejected for the spelling.
        /// </summary>
        private static readonly Dictionary<string, string> ArgumentAliases = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["TiaHmiUnified/scriptSearch/screenName"] = "names"
        };

        /// <summary>
        /// Renames the aliases of <see cref="ArgumentAliases"/> to the documented argument unless that one is given too.
        /// Returns one note per renamed argument for the call's notices.
        /// </summary>
        public static IReadOnlyList<string> ApplyArgumentAliases(string toolName, McpToolOperation operation, IDictionary<string, string> arguments)
        {
            var notes = new List<string>();
            if (arguments == null || operation == null)
            {
                return notes;
            }

            foreach (var given in arguments.Keys.ToArray())
            {
                if (!ArgumentAliases.TryGetValue(toolName + "/" + operation.Operation + "/" + given, out var documented)
                    || arguments.ContainsKey(documented)
                    || operation.Parameters.Any(p => string.Equals(p.Name, given, StringComparison.Ordinal)))
                {
                    continue;
                }

                arguments[documented] = arguments[given];
                arguments.Remove(given);
                notes.Add("Argument '" + given + "' was taken as '" + documented + "', the name this operation documents.");
            }

            return notes;
        }

        /// <summary>A required argument that is missing while a related one was given in its place.</summary>
        private static readonly (string Missing, string Given, string Note)[] MisplacedArguments =
        {
            ("screenName", "nameFilter", "nameFilter only filters the items; the screen goes in screenName."),
            ("name", "tagTable", "The tag table goes in name.")
        };

        internal static string DescribeArgumentNote(string toolName, string operation, string argument)
        {
            return ArgumentNotes.TryGetValue(toolName + "/" + operation + "/" + argument, out var note) ? note : null;
        }

        /// <summary>The closest valid name: a known synonym, same name in other case, then containment, then a small edit distance.</summary>
        internal static string Suggest(string unknown, IReadOnlyCollection<string> valid)
        {
            if (string.IsNullOrEmpty(unknown))
            {
                return null;
            }

            if (Synonyms.TryGetValue(unknown, out var synonyms))
            {
                var synonym = synonyms.FirstOrDefault(s => s == McpToolRegistry.WaitKey || valid.Contains(s, StringComparer.Ordinal));
                if (synonym != null)
                {
                    return synonym;
                }
            }

            if (valid.Count == 0)
            {
                return null;
            }

            var sameIgnoringCase = valid.FirstOrDefault(v => string.Equals(v, unknown, StringComparison.OrdinalIgnoreCase));
            if (sameIgnoringCase != null)
            {
                return sameIgnoringCase;
            }

            var lower = unknown.ToLowerInvariant();
            var containing = valid
                .Where(v => v.ToLowerInvariant().Contains(lower) || lower.Contains(v.ToLowerInvariant()))
                .OrderBy(v => Math.Abs(v.Length - unknown.Length))
                .FirstOrDefault();
            if (containing != null && Math.Min(unknown.Length, containing.Length) >= 3)
            {
                return containing;
            }

            var best = valid
                .Select(v => new { v, d = Distance(lower, v.ToLowerInvariant()) })
                .OrderBy(x => x.d)
                .First();
            return best.d <= Math.Max(2, unknown.Length / 3) ? best.v : null;
        }

        /// <summary>The text up to the first full stop that ends a sentence; the stop of "e.g." or "i.e." does not.</summary>
        internal static string FirstSentence(string text)
        {
            var trimmed = text.Trim();
            var from = 0;
            while (true)
            {
                var end = trimmed.IndexOf(". ", from, StringComparison.Ordinal);
                if (end <= 0)
                {
                    return trimmed;
                }

                var head = trimmed.Substring(0, end + 1);
                if (!head.EndsWith("e.g.", StringComparison.OrdinalIgnoreCase)
                    && !head.EndsWith("i.e.", StringComparison.OrdinalIgnoreCase)
                    && !head.EndsWith("etc.", StringComparison.OrdinalIgnoreCase)
                    && !head.EndsWith("max.", StringComparison.OrdinalIgnoreCase)
                    && !head.EndsWith("min.", StringComparison.OrdinalIgnoreCase))
                {
                    return head;
                }

                from = end + 1;
            }
        }

        private static int Distance(string a, string b)
        {
            var d = new int[a.Length + 1, b.Length + 1];
            for (var i = 0; i <= a.Length; i++)
            {
                d[i, 0] = i;
            }

            for (var j = 0; j <= b.Length; j++)
            {
                d[0, j] = j;
            }

            for (var i = 1; i <= a.Length; i++)
            {
                for (var j = 1; j <= b.Length; j++)
                {
                    var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                    d[i, j] = Math.Min(Math.Min(d[i - 1, j] + 1, d[i, j - 1] + 1), d[i - 1, j - 1] + cost);
                }
            }

            return d[a.Length, b.Length];
        }

        /// <summary>Arguments that name files or folders on the machine of the MCP server.</summary>
        private static readonly string[] FileSystemArguments =
        {
            "path", "directory", "targetPath", "sourcePath", "importDir", "exportDir", "archivePath", "targetDirectory",
            "documentDirectory", "sourceFile", "logoPath", "htmlDirectory", "certificatePath", "archiveDirectory"
        };

        /// <summary>
        /// nameFilter is a substring match, so <c>*</c> matched no object name and get/list returned nothing. Leading and
        /// trailing <c>*</c> are dropped; a filter of only <c>*</c> is removed, which selects every object. Operations that refuse a
        /// call without any selection (<see cref="SelectionRequiredMethods"/>) keep the <c>*</c> and treat it as every object.
        /// Returns true when the argument was changed.
        /// </summary>
        public static bool NormalizeNameFilter(IDictionary<string, string> arguments, string bridgeMethod = null)
        {
            if (arguments == null || !arguments.TryGetValue(NameFilterKey, out var raw) || raw == null)
            {
                return false;
            }

            var trimmed = raw.Trim();
            var stripped = trimmed.Trim('*').Trim();
            if (string.Equals(stripped, trimmed, StringComparison.Ordinal))
            {
                return false;
            }

            if (stripped.Length == 0 && trimmed.Length > 0 && SelectionRequiredMethods.Contains(bridgeMethod, StringComparer.OrdinalIgnoreCase))
            {
                arguments[NameFilterKey] = SelectAllNameFilter;
            }
            else if (stripped.Length == 0)
            {
                arguments.Remove(NameFilterKey);
            }
            else
            {
                arguments[NameFilterKey] = stripped;
            }

            return true;
        }

        private const string NameFilterKey = "nameFilter";

        /// <summary>nameFilter value that selects every object.</summary>
        internal const string SelectAllNameFilter = "*";

        /// <summary>Methods of TiaOpennessPlcSoftwareOperations.GetPlcObject: without name, names, groupPath or nameFilter they fail.</summary>
        private static readonly string[] SelectionRequiredMethods =
        {
            "tia.project.plc.block.get", "tia.project.plc.tag_table.get", "tia.project.plc.type.get"
        };

        /// <summary>
        /// Null unless a file system argument holds a relative path. The server resolved such paths against its own working
        /// directory (the UI's bin folder): archive and open did not find the project, and an export wrote 285 files there.
        /// Values without a folder separator or file extension (a project name, an index) pass.
        /// </summary>
        public static TiaMcpException CheckRelativePaths(string toolName, McpToolOperation operation, IDictionary<string, string> arguments)
        {
            if (arguments == null)
            {
                return null;
            }

            var relative = new List<string>();
            foreach (var name in FileSystemArguments)
            {
                if (!arguments.TryGetValue(name, out var value) || string.IsNullOrWhiteSpace(value))
                {
                    continue;
                }

                var text = value.Trim();
                if (IsRelativeFileSystemPath(text, projectKey: name == "path"))
                {
                    relative.Add(name + " '" + text + "'");
                }
            }

            if (relative.Count == 0)
            {
                return null;
            }

            var label = toolName + "(" + operation.Operation + (operation.ObjectKind == null ? string.Empty : ", " + operation.ObjectKind) + ")";
            return new TiaMcpException(
                McpErrorCodes.InvalidArgument,
                label + ": " + string.Join(", ", relative) + (relative.Count == 1 ? " is a relative path" : " are relative paths")
                + ". The server would resolve it against its own folder, not the caller's. The call was rejected and nothing was changed.",
                "Pass absolute paths, e.g. C:\\Projects\\Sample\\Sample.ap21.");
        }

        internal static bool IsRelativeFileSystemPath(string value, bool projectKey = false)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            var text = value.Trim();
            var looksLikePath = text.IndexOf('\\') >= 0 || text.IndexOf('/') >= 0
                || System.Text.RegularExpressions.Regex.IsMatch(
                    text,
                    projectKey ? @"\.z?ap\d+$" : @"\.[A-Za-z][A-Za-z0-9]{1,5}$",
                    System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            if (!looksLikePath)
            {
                return false;
            }

            try
            {
                return !System.IO.Path.IsPathRooted(text) || text.StartsWith("\\", StringComparison.Ordinal) && !text.StartsWith("\\\\", StringComparison.Ordinal);
            }
            catch (ArgumentException)
            {
                // Invalid characters: not a path the server could resolve either way.
                return false;
            }
        }
    }
}
