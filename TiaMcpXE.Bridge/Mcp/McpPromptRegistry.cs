// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>One named argument of an MCP prompt template.</summary>
    public sealed class McpPromptArgument
    {
        public McpPromptArgument(string name, string description, bool required)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Description = description ?? throw new ArgumentNullException(nameof(description));
            Required = required;
        }

        public string Name { get; }

        public string Description { get; }

        public bool Required { get; }
    }

    /// <summary>
    /// One MCP prompt template exposed via <c>prompts/list</c> and rendered by <c>prompts/get</c>.
    /// Prose rules: English, <c>ToolName(operation)</c> references, canonical argument keys.
    /// </summary>
    public sealed class McpPromptDefinition
    {
        public McpPromptDefinition(
            string name,
            string description,
            McpPromptArgument[] arguments,
            Func<IDictionary<string, string>, string> render)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Description = description ?? throw new ArgumentNullException(nameof(description));
            Arguments = arguments ?? Array.Empty<McpPromptArgument>();
            Render = render ?? throw new ArgumentNullException(nameof(render));
        }

        public string Name { get; }

        public string Description { get; }

        public McpPromptArgument[] Arguments { get; }

        public Func<IDictionary<string, string>, string> Render { get; }
    }

    /// <summary>
    /// Canonical MCP prompt surface: workflow templates that guide LLMs to the correct
    /// <see cref="McpToolRegistry"/> tools. Single source of truth under <c>TiaMcpXE.Bridge/Mcp/</c>.
    /// </summary>
    public static partial class McpPromptRegistry
    {
        private static readonly Lazy<IReadOnlyList<McpPromptDefinition>> LazyPrompts =
            new Lazy<IReadOnlyList<McpPromptDefinition>>(BuildAllPrompts);

        public static IReadOnlyList<McpPromptDefinition> Prompts => LazyPrompts.Value;

        /// <summary>Builds the MCP <c>prompts/list</c> payload.</summary>
        public static object[] BuildPromptList()
        {
            return Prompts.Select(BuildPromptListEntry).ToArray();
        }

        /// <summary>
        /// Renders a prompt by name. Validates required arguments (case-insensitive keys).
        /// </summary>
        public static bool TryRenderPrompt(
            string promptName,
            IDictionary<string, string> arguments,
            out string text,
            out string error)
        {
            text = null;
            error = null;
            arguments = arguments ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            var prompt = Prompts.FirstOrDefault(
                p => string.Equals(p.Name, promptName, StringComparison.OrdinalIgnoreCase));
            if (prompt == null)
            {
                error = "Unknown prompt: " + promptName + ". Available prompts: "
                    + string.Join(", ", Prompts.Select(p => p.Name)) + ".";
                return false;
            }

            foreach (var arg in prompt.Arguments.Where(a => a.Required))
            {
                if (!TryGetArg(arguments, arg.Name, out var value) || string.IsNullOrWhiteSpace(value))
                {
                    error = "Prompt '" + prompt.Name + "' requires argument '" + arg.Name + "'.";
                    return false;
                }
            }

            text = prompt.Render(arguments);
            return true;
        }

        private static object BuildPromptListEntry(McpPromptDefinition prompt)
        {
            return new
            {
                name = prompt.Name,
                description = prompt.Description,
                arguments = prompt.Arguments.Select(a => new
                {
                    name = a.Name,
                    description = a.Description,
                    required = a.Required
                }).ToArray()
            };
        }

        private static bool TryGetArg(IDictionary<string, string> arguments, string name, out string value)
        {
            if (arguments.TryGetValue(name, out value))
            {
                return true;
            }

            foreach (var pair in arguments)
            {
                if (string.Equals(pair.Key, name, StringComparison.OrdinalIgnoreCase))
                {
                    value = pair.Value;
                    return true;
                }
            }

            value = null;
            return false;
        }

        private static string GetArg(IDictionary<string, string> arguments, string name)
        {
            return TryGetArg(arguments, name, out var value) ? value : string.Empty;
        }

        private static McpPromptDefinition Prompt(
            string name,
            string description,
            McpPromptArgument[] arguments,
            Func<IDictionary<string, string>, string> render)
        {
            return new McpPromptDefinition(name, description, arguments, render);
        }

        private static McpPromptArgument Arg(string name, string description, bool required = true)
        {
            return new McpPromptArgument(name, description, required);
        }

        private static McpPromptArgument[] NoArgs()
        {
            return Array.Empty<McpPromptArgument>();
        }

        private static string Step(int number, string text)
        {
            return number + ". " + text;
        }

        private static string RefResource(string uri)
        {
            return "Guide: " + uri;
        }

        private static string RefTool(string tool, string operation, string objectKind = null)
        {
            return objectKind == null
                ? tool + "(" + operation + ")"
                : tool + "(" + operation + ", " + objectKind + ")";
        }

        private static McpPromptDefinition MetaResourcePrompt(string name, string description, string resourceUri, string topicHint)
        {
            return Prompt(
                name,
                description,
                NoArgs(),
                _ => "Read the MCP documentation resource before continuing.\r\n\r\n"
                    + Step(1, "resources/read — uri: " + resourceUri)
                    + "\r\n"
                    + Step(2, topicHint)
                    + "\r\n\r\n"
                    + RefResource(resourceUri));
        }

        private static IReadOnlyList<McpPromptDefinition> BuildAllPrompts()
        {
            return new[]
            {
                BuildEnsureTiaSessionPrompt(),
                BuildAttachToRunningTiaPrompt(),
                BuildStartTiaWithUiPrompt(),
                BuildCheckBridgeStatusPrompt(),
                BuildOpenProjectPrompt(),
                BuildCreateAndOpenProjectPrompt(),
                BuildSaveAndCloseProjectPrompt(),
                BuildGettingStartedPrompt(),
                BuildListProjectDevicesPrompt(),
                BuildSearchCatalogDevicePrompt(),
                BuildDiscoverNetworkInterfacesPrompt(),
                BuildListPlcBlocksPrompt(),
                BuildListPlcTagTablesPrompt(),
                BuildListHmiScreensPrompt(),
                BuildExportPlcBlockPrompt(),
                BuildImportPlcBlockPrompt(),
                BuildExportPlcTagTablePrompt(),
                BuildImportPlcTagTablePrompt(),
                BuildRetrofitPlcProgramPrompt(),
                BuildCompileProjectPrompt(),
                BuildExportAllConsistentBlocksPrompt(),
                BuildExportDefaultTagTablePrompt(),
                BuildCreatePlcFromCatalogPrompt(),
                BuildSetDeviceItemIoAddressPrompt(),
                BuildConfigureProfinetNodePrompt(),
                BuildIntegrateHmiConnectionPrompt(),
                BuildCreateProfinetSubnetPrompt(),
                BuildProvisionProfinetDevicesPrompt(),
                BuildCreateHmiScreenWithLinePrompt(),
                BuildExportHmiTagTableXmlPrompt(),
                BuildImportHmiTagTableXmlPrompt(),
                BuildConfigureHmiStatusLampPrompt(),
                BuildConfigureHmiRangeDynamizationPrompt(),
                BuildEnableHmiLanguageForLoggingPrompt(),
                BuildConfigureHmiRuntimeSettingPrompt(),
                BuildConfigureHmiConnectionPrompt(),
                BuildExportHmiConnectionPrompt(),
                BuildOpenGlobalLibraryPrompt(),
                BuildInstantiateDeviceFolderMasterCopyPrompt(),
                BuildAddTestUmacUserPrompt(),
                BuildEnableAnonymousUserPrompt(),
                BuildDisableCpuConfidentialPlcConfigurationPrompt(),
                BuildEnsureWebserverCertificatePrompt(),
                BuildExchangeHardwareViaAmlPrompt(),
                BuildReadPlcSoftwareGuidePrompt(),
                BuildReadConnectionGuidePrompt(),
                BuildReadNetworkGuidePrompt(),
                BuildReadDeviceItemsGuidePrompt(),
                BuildReadLibraryGuidePrompt(),
                BuildReadHmiUnifiedGuidePrompt(),
                BuildReadHmiUnifiedRuntimeSettingsGuidePrompt(),
                BuildReadHmiUnifiedConnectionsGuidePrompt(),
                BuildReadUmacGuidePrompt(),
                BuildReadPlcMasterSecretGuidePrompt(),
                BuildReadPlcCertificatesGuidePrompt(),
                BuildReadGettingStartedGuidePrompt(),
                BuildReadDialogsGuidePrompt(),
                BuildReadCaxGuidePrompt(),
                BuildMultiuserExclusiveSessionPrompt(),
                BuildMultiuserServerProjectCommitPrompt(),
                BuildMultiuserLocalSessionPrompt(),
                BuildReadMultiuserGuidePrompt()
            };
        }
    }
}
