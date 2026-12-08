// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// One flattened <c>TransferResultMessage</c> of a CAx export or import. TIA nests a message per object
    /// ("ET200SP_Pump is being imported.") and gives every parent the worst state of its children, so only leaf messages
    /// carry the actual warning or error.
    /// </summary>
    internal sealed class CaxTransferMessage
    {
        private static readonly Regex ObjectMessage = new Regex(
            @"^(?:Subnet:\s*)?(?<name>.+?) is being (?:imported|exported)\.?$",
            RegexOptions.Compiled | RegexOptions.CultureInvariant);

        internal CaxTransferMessage(int depth, string state, string text)
        {
            Depth = depth;
            State = state;
            Text = text ?? string.Empty;
        }

        internal int Depth { get; }

        internal string State { get; }

        internal string Text { get; }

        internal bool IsLeaf { get; set; } = true;

        /// <summary>Object name of a per-object progress message, or null for other texts.</summary>
        internal static string ObjectName(string text)
        {
            var match = ObjectMessage.Match((text ?? string.Empty).Trim());
            return match.Success ? match.Groups["name"].Value : null;
        }

        /// <summary>
        /// Warning and Error leaves in tree order with <c>context</c>: the chain of object names above them
        /// (e.g. <c>ET200SP_Pump/Rack_0/F-DI_1</c>).
        /// </summary>
        internal static object[] Problems(IReadOnlyList<CaxTransferMessage> flat, int max)
        {
            var problems = new List<object>();
            var chain = new List<KeyValuePair<int, string>>();
            foreach (var message in flat)
            {
                chain.RemoveAll(c => c.Key >= message.Depth);
                var name = ObjectName(message.Text);
                if (!message.IsLeaf)
                {
                    if (name != null)
                    {
                        chain.Add(new KeyValuePair<int, string>(message.Depth, name));
                    }

                    continue;
                }

                if (!IsProblem(message.State) || problems.Count >= max)
                {
                    continue;
                }

                problems.Add(new
                {
                    state = message.State,
                    context = chain.Count == 0 ? null : string.Join("/", chain.Select(c => c.Value)),
                    message = message.Text
                });
            }

            return problems.ToArray();
        }

        private static bool IsProblem(string state)
        {
            return string.Equals(state, "Warning", StringComparison.OrdinalIgnoreCase)
                || string.Equals(state, "Error", StringComparison.OrdinalIgnoreCase);
        }
    }
}
