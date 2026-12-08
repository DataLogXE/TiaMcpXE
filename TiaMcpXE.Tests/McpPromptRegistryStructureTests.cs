// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Structural invariants of <see cref="McpPromptRegistry"/>.</summary>
    [TestClass]
    public sealed class McpPromptRegistryStructureTests
    {
        private static readonly Regex ResourceUriPattern = new Regex(
            @"tia-mcp://docs/[a-z0-9\-]+",
            RegexOptions.Compiled);

        [TestMethod]
        public void PromptNamesAreUnique()
        {
            var duplicates = McpPromptRegistry.Prompts
                .GroupBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1)
                .Select(g => g.Key)
                .ToArray();
            Assert.AreEqual(0, duplicates.Length, "Duplicate prompt names: " + string.Join(", ", duplicates));
        }

        [TestMethod]
        public void RequiredArgumentsExistInArgumentsList()
        {
            foreach (var prompt in McpPromptRegistry.Prompts)
            {
                var names = new HashSet<string>(prompt.Arguments.Select(a => a.Name), StringComparer.Ordinal);
                var missingRequired = prompt.Arguments.Where(a => a.Required && !names.Contains(a.Name)).ToArray();
                Assert.AreEqual(0, missingRequired.Length, prompt.Name + ": invalid required argument metadata.");

                foreach (var arg in prompt.Arguments.Where(a => a.Required))
                {
                    Assert.IsTrue(names.Contains(arg.Name), prompt.Name + ": required arg '" + arg.Name + "' missing.");
                }
            }
        }

        [TestMethod]
        public void BuildPromptListMatchesPromptCount()
        {
            var list = McpPromptRegistry.BuildPromptList();
            Assert.AreEqual(McpPromptRegistry.Prompts.Count, list.Length);
        }

        [TestMethod]
        public void EveryPromptRendersWithDummyArguments()
        {
            foreach (var prompt in McpPromptRegistry.Prompts)
            {
                var args = BuildDummyArguments(prompt);
                Assert.IsTrue(
                    McpPromptRegistry.TryRenderPrompt(prompt.Name, args, out var text, out var error),
                    prompt.Name + ": " + error);
                Assert.IsFalse(string.IsNullOrWhiteSpace(text), prompt.Name + ": rendered text is empty.");
            }
        }

        [TestMethod]
        public void PromptDescriptionLengthIsWithinBounds()
        {
            foreach (var prompt in McpPromptRegistry.Prompts)
            {
                var length = prompt.Description.Trim().Length;
                Assert.IsTrue(
                    length >= 10 && length <= 200,
                    prompt.Name + ": description length " + length + " outside 10..200.");
            }
        }

        [TestMethod]
        public void MetaPromptResourceUrisAreRegistered()
        {
            var allowed = new HashSet<string>(McpServerInstructions.AllDocumentationResourceUris, StringComparer.Ordinal);
            var offenders = new List<string>();

            foreach (var prompt in McpPromptRegistry.Prompts.Where(p => p.Name.StartsWith("Read", StringComparison.Ordinal)))
            {
                var args = BuildDummyArguments(prompt);
                McpPromptRegistry.TryRenderPrompt(prompt.Name, args, out var text, out _);
                foreach (Match match in ResourceUriPattern.Matches(text))
                {
                    if (!allowed.Contains(match.Value))
                    {
                        offenders.Add(prompt.Name + ": unregistered uri '" + match.Value + "'");
                    }
                }
            }

            Assert.AreEqual(0, offenders.Count, string.Join("; ", offenders));
        }

        [TestMethod]
        public void MissingRequiredArgumentFailsRender()
        {
            Assert.IsFalse(
                McpPromptRegistry.TryRenderPrompt("AttachToRunningTia", new Dictionary<string, string>(), out _, out var error));
            StringAssert.Contains(error, "processId");
        }

        private static Dictionary<string, string> BuildDummyArguments(McpPromptDefinition prompt)
        {
            var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var arg in prompt.Arguments)
            {
                args[arg.Name] = "test-" + arg.Name;
            }

            return args;
        }
    }
}
