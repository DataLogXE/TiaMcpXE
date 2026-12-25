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
    /// <summary>
    /// Cross-reference checks: prose in tool documentation and server instructions may only reference
    /// tools and operations that exist in <see cref="McpToolRegistry"/> (notation: <c>ToolName(operation)</c>).
    /// </summary>
    [TestClass]
    public sealed class McpToolCrossReferenceTests
    {
        private static readonly Regex ToolReference = new Regex(
            @"\b(?<tool>Tia[A-Za-z]+)\((?<ops>[A-Za-z ,/]+)\)",
            RegexOptions.Compiled);

        private static readonly Regex BareTiaToken = new Regex(
            @"\b(?<token>Tia[A-Z][A-Za-z]*)\b",
            RegexOptions.Compiled);

        /// <summary>Non-tool identifiers that legitimately start with Tia.</summary>
        private static readonly HashSet<string> AllowedBareTokens = new HashSet<string>(StringComparer.Ordinal)
        {
            "TiaPortal",
            "TiaMcpXE",
            "TiaBridgeService"
        };

        [TestMethod]
        public void ToolOperationReferencesInDescriptionsExist()
        {
            AssertReferencesValid(CollectRegistryProse());
        }

        private static IEnumerable<(string Context, string Text)> CollectServerInstructionProse()
        {
            yield return ("McpServerInstructions.ServerConnectionGuideShort", McpServerInstructions.ServerConnectionGuideShort);
            yield return ("McpServerInstructions.ToolPrerequisiteAttachedSession", McpServerInstructions.ToolPrerequisiteAttachedSession);
            yield return ("McpServerInstructions.ConnectionGuideMarkdown", McpServerInstructions.ConnectionGuideMarkdown);
            yield return ("McpServerInstructions.DeviceItemGuideMarkdown", McpServerInstructions.DeviceItemGuideMarkdown);
            yield return ("McpServerInstructions.GettingStartedGuideMarkdown", McpServerInstructions.GettingStartedGuideMarkdown);
            yield return ("McpServerInstructions.NetworkGuideMarkdown", McpServerInstructions.NetworkGuideMarkdown);
            yield return ("McpServerInstructions.LibraryGuideMarkdown", McpServerInstructions.LibraryGuideMarkdown);
            yield return ("McpServerInstructions.PlcSoftwareGuideMarkdown", McpServerInstructions.PlcSoftwareGuideMarkdown);
            yield return ("McpServerInstructions.HmiUnifiedGuideMarkdown", McpServerInstructions.HmiUnifiedGuideMarkdown);
            yield return ("McpServerInstructions.HmiUnifiedRuntimeSettingsGuideMarkdown", McpServerInstructions.HmiUnifiedRuntimeSettingsGuideMarkdown);
            yield return ("McpServerInstructions.HmiUnifiedConnectionsGuideMarkdown", McpServerInstructions.HmiUnifiedConnectionsGuideMarkdown);
            yield return ("McpServerInstructions.UmacGuideMarkdown", McpServerInstructions.UmacGuideMarkdown);
            yield return ("McpServerInstructions.PlcMasterSecretGuideMarkdown", McpServerInstructions.PlcMasterSecretGuideMarkdown);
            yield return ("McpServerInstructions.PlcCertificatesGuideMarkdown", McpServerInstructions.PlcCertificatesGuideMarkdown);
            yield return ("McpServerInstructions.DialogsGuideMarkdown", McpServerInstructions.DialogsGuideMarkdown);
            yield return ("McpServerInstructions.RecipesGuideMarkdown", McpServerInstructions.RecipesGuideMarkdown);
            yield return ("McpServerInstructions.PlcOnlineGuideMarkdown", McpServerInstructions.PlcOnlineGuideMarkdown);
            yield return ("McpServerInstructions.Step7ProjectGuideMarkdown", McpServerInstructions.Step7ProjectGuideMarkdown);
            foreach (var (id, text) in TiaCompileDiagnostics.RuleTexts)
            {
                yield return ("TiaCompileDiagnostics." + id, text);
            }
        }

        [TestMethod]
        public void ToolOperationReferencesInPromptsExist()
        {
            AssertReferencesValid(CollectPromptProse());
        }

        [TestMethod]
        public void DocumentationResourceUrisInPromptsAreRegistered()
        {
            var allowed = new HashSet<string>(McpServerInstructions.AllDocumentationResourceUris, StringComparer.Ordinal);
            var uriPattern = new Regex(@"tia-mcp://docs/[a-z0-9\-]+", RegexOptions.Compiled);
            var offenders = new List<string>();

            foreach (var (context, text) in CollectPromptProse())
            {
                foreach (Match match in uriPattern.Matches(text))
                {
                    if (!allowed.Contains(match.Value))
                    {
                        offenders.Add(context + ": unregistered resource uri '" + match.Value + "'");
                    }
                }
            }

            Assert.AreEqual(0, offenders.Count, string.Join("; ", offenders));
        }

        private static IEnumerable<(string Context, string Text)> CollectPromptProse()
        {
            foreach (var prompt in McpPromptRegistry.Prompts)
            {
                yield return (prompt.Name + ".Description", prompt.Description);

                var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var arg in prompt.Arguments)
                {
                    args[arg.Name] = "sample";
                }

                if (McpPromptRegistry.TryRenderPrompt(prompt.Name, args, out var rendered, out _))
                {
                    yield return (prompt.Name + ".Render", rendered);
                }
            }
        }

        [TestMethod]
        public void ToolOperationReferencesInServerInstructionsExist()
        {
            AssertReferencesValid(CollectServerInstructionProse());
        }

        [TestMethod]
        public void DocumentationResourceUrisInProseAreRegistered()
        {
            var allowed = new HashSet<string>(McpServerInstructions.AllDocumentationResourceUris, StringComparer.Ordinal);
            var uriPattern = new Regex(@"tia-mcp://docs/[a-z0-9\-]+", RegexOptions.Compiled);
            var offenders = new List<string>();

            foreach (var (context, text) in CollectRegistryProse().Concat(CollectServerInstructionProse()))
            {
                foreach (Match match in uriPattern.Matches(text))
                {
                    if (!allowed.Contains(match.Value))
                    {
                        offenders.Add(context + ": unregistered resource uri '" + match.Value + "'");
                    }
                }
            }

            Assert.AreEqual(0, offenders.Count, string.Join("; ", offenders));
        }

        [TestMethod]
        public void BareTiaTokensAreToolNamesOrAllowedIdentifiers()
        {
            var toolNames = new HashSet<string>(McpToolRegistry.Tools.Select(t => t.Name), StringComparer.Ordinal);
            var offenders = new List<string>();

            foreach (var (context, text) in CollectRegistryProse().Concat(CollectServerInstructionProse()))
            {
                foreach (Match match in BareTiaToken.Matches(text))
                {
                    var token = match.Groups["token"].Value;
                    if (!toolNames.Contains(token) && !AllowedBareTokens.Contains(token))
                    {
                        offenders.Add(context + ": unknown Tia token '" + token + "'");
                    }
                }
            }

            var distinct = offenders.Distinct().ToArray();
            Assert.AreEqual(
                0,
                distinct.Length,
                "Prose references identifiers that are neither registry tools nor allowed terms (old tool names?): "
                + string.Join("; ", distinct));
        }

        private static void AssertReferencesValid(IEnumerable<(string Context, string Text)> texts)
        {
            var tools = McpToolRegistry.Tools.ToDictionary(t => t.Name, t => t, StringComparer.Ordinal);
            var offenders = new List<string>();

            foreach (var (context, text) in texts)
            {
                foreach (Match match in ToolReference.Matches(text))
                {
                    var toolName = match.Groups["tool"].Value;
                    if (!tools.TryGetValue(toolName, out var tool))
                    {
                        offenders.Add(context + ": reference to unknown tool '" + toolName + "'");
                        continue;
                    }

                    // "TiaInstance(list / attach / start)" and "TiaPlcSoftware(list, block)" list several tokens;
                    // every token must be either an operation of the tool or one of its objectKind values.
                    var tokens = match.Groups["ops"].Value
                        .Split(new[] { ',', '/' }, StringSplitOptions.RemoveEmptyEntries)
                        .Select(t => t.Trim())
                        .Where(t => t.Length > 0);
                    var operations = new HashSet<string>(tool.Operations.Select(o => o.Operation), StringComparer.Ordinal);
                    var kinds = new HashSet<string>(
                        tool.Operations.Where(o => o.ObjectKind != null).Select(o => o.ObjectKind),
                        StringComparer.Ordinal);

                    foreach (var token in tokens)
                    {
                        if (!operations.Contains(token) && !kinds.Contains(token))
                        {
                            offenders.Add(context + ": '" + toolName + "(" + token + ")' does not exist");
                        }
                    }
                }
            }

            var distinct = offenders.Distinct().ToArray();
            Assert.AreEqual(0, distinct.Length, string.Join("; ", distinct));
        }

        private static IEnumerable<(string Context, string Text)> CollectRegistryProse()
        {
            foreach (var tool in McpToolRegistry.Tools)
            {
                yield return (tool.Name + ".Description", tool.Description);
                foreach (var op in tool.Operations)
                {
                    var context = tool.Name + "(" + op.Operation + ")";
                    yield return (context + ".Description", op.Description);
                    yield return (context + ".Summary", op.Summary);
                    foreach (var parameter in op.Parameters)
                    {
                        yield return (context + "." + parameter.Name, parameter.Description);
                    }
                }
            }
        }
    }
}
