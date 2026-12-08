// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// One tool call of a remedy, in the shape a client can execute directly: tool, operation and arguments.
    /// </summary>
    internal sealed class McpGuidanceCall
    {
        public McpGuidanceCall(string tool, string operation, IDictionary<string, object> args = null)
        {
            Tool = tool;
            Operation = operation;
            Args = args == null || args.Count == 0 ? null : new SortedDictionary<string, object>(args, StringComparer.Ordinal);
        }

        public string Tool { get; }

        public string Operation { get; }

        public IDictionary<string, object> Args { get; }

        /// <summary>Prose form <c>Tool(operation)</c> used in hints.</summary>
        public override string ToString() => Tool + "(" + Operation + ")";

        internal object ToPayload() => new { tool = Tool, operation = Operation, args = Args };
    }

    /// <summary>One way out of a failed call: what to run and what it costs.</summary>
    internal sealed class McpGuidanceOption
    {
        public McpGuidanceOption(string label, string consequence, params McpGuidanceCall[] operations)
        {
            Label = label;
            Consequence = consequence;
            Operations = operations ?? Array.Empty<McpGuidanceCall>();
        }

        public string Label { get; }

        public string Consequence { get; }

        public IReadOnlyList<McpGuidanceCall> Operations { get; }

        internal object ToPayload() => new
        {
            label = Label,
            operations = Operations.Select(o => o.ToPayload()).ToList(),
            consequence = Consequence
        };
    }

    /// <summary>
    /// Error <c>details</c> and result fields that tell a client what is missing, how to fix it and where it stands
    /// (ground rules: name the concrete prerequisite, offer several executable options with their
    /// consequences, and always report the context with sensible next operations). The server never picks an option
    /// that lowers security; it names the blocker and leaves the decision to the client.
    /// </summary>
    internal static class McpGuidance
    {
        /// <summary>Payload <c>{missing, options, context, nextSteps}</c>; empty parts are left out.</summary>
        public static Dictionary<string, object> Build(
            IEnumerable<string> missing,
            IEnumerable<McpGuidanceOption> options,
            object context = null,
            IEnumerable<string> nextSteps = null)
        {
            var payload = new Dictionary<string, object>(StringComparer.Ordinal);
            var missingList = (missing ?? Enumerable.Empty<string>()).Where(m => !string.IsNullOrWhiteSpace(m)).ToList();
            if (missingList.Count > 0)
            {
                payload["missing"] = missingList;
            }

            var optionList = (options ?? Enumerable.Empty<McpGuidanceOption>()).Where(o => o != null).ToList();
            if (optionList.Count > 0)
            {
                payload["options"] = optionList.Select(o => o.ToPayload()).ToList();
            }

            if (context != null)
            {
                payload["context"] = context;
            }

            var steps = (nextSteps ?? Enumerable.Empty<string>()).Where(s => !string.IsNullOrWhiteSpace(s)).ToList();
            if (steps.Count > 0)
            {
                payload["nextSteps"] = steps;
            }

            return payload;
        }

        /// <summary>One-line summary of the options for the error hint, e.g. <c>Options: secure (...); test only (...).</c></summary>
        public static string Summarize(IEnumerable<McpGuidanceOption> options)
        {
            var parts = (options ?? Enumerable.Empty<McpGuidanceOption>())
                .Where(o => o != null)
                .Select(o => o.Label + ": " + string.Join(" + ", o.Operations.Select(c => c.ToString())))
                .ToList();
            return parts.Count == 0 ? string.Empty : "Options (details.options): " + string.Join("; ", parts) + ".";
        }

        /// <summary>Argument dictionary from name/value pairs; null values are dropped.</summary>
        public static Dictionary<string, object> Args(params (string Name, object Value)[] pairs)
        {
            var args = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var (name, value) in pairs ?? Array.Empty<(string, object)>())
            {
                if (!string.IsNullOrWhiteSpace(name) && value != null)
                {
                    args[name] = value;
                }
            }

            return args;
        }
    }
}
