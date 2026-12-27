// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>One named string argument of an MCP tool operation (canonical key as consumed by <see cref="TiaBridgeService"/>).</summary>
    public sealed class McpToolParameter
    {
        public McpToolParameter(string name, string description)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Description = description ?? throw new ArgumentNullException(nameof(description));
        }

        public string Name { get; }

        public string Description { get; }
    }

    /// <summary>
    /// One operation of a domain tool: maps an <c>operation</c> value (plus optional <c>objectKind</c>)
    /// to a single bridge method with its own documentation and parameter schema.
    /// </summary>
    public sealed class McpToolOperation
    {
        public McpToolOperation(
            string operation,
            string objectKind,
            string bridgeMethod,
            string summary,
            string description,
            string[] required,
            McpToolParameter[] parameters,
            bool destructive,
            bool? readOnly = null)
        {
            Operation = operation ?? throw new ArgumentNullException(nameof(operation));
            ObjectKind = objectKind;
            BridgeMethod = bridgeMethod ?? throw new ArgumentNullException(nameof(bridgeMethod));
            Summary = summary ?? throw new ArgumentNullException(nameof(summary));
            Description = description ?? throw new ArgumentNullException(nameof(description));
            Required = required ?? Array.Empty<string>();
            Parameters = parameters ?? Array.Empty<McpToolParameter>();
            Destructive = destructive;
            if (destructive && readOnly == true)
            {
                throw new ArgumentException("Operation '" + operation + "' cannot be destructive and read-only.", nameof(readOnly));
            }

            ReadOnlyOverride = readOnly;
        }

        public string Operation { get; }

        /// <summary>Optional second discriminator (only TiaPlcSoftware: block | tagTable | type).</summary>
        public string ObjectKind { get; }

        public string BridgeMethod { get; }

        /// <summary>Very short phrase for the tool-level operation list (2-6 words).</summary>
        public string Summary { get; }

        /// <summary>Operation documentation body; the <c>Bridge: {method}</c> suffix is appended automatically.</summary>
        public string Description { get; }

        public string[] Required { get; }

        public McpToolParameter[] Parameters { get; }

        public bool Destructive { get; }

        /// <summary>
        /// Explicit classification that takes precedence over the operation name (e.g. exports that only write
        /// files outside the project are read-only for TIA); null keeps the name-based rule.
        /// </summary>
        public bool? ReadOnlyOverride { get; }

        /// <summary>
        /// True when the operation does not change TIA state: <see cref="ReadOnlyOverride"/> when set, otherwise
        /// derived from the operation name (see <see cref="McpToolRegistry.IsReadOnlyOperationName"/>); never
        /// true for destructive operations.
        /// </summary>
        public bool ReadOnly => !Destructive && (ReadOnlyOverride ?? McpToolRegistry.IsReadOnlyOperationName(Operation));

        /// <summary>
        /// True for operations answered by the MCP dispatcher itself (bridge method prefix
        /// <see cref="McpToolRegistry.DispatcherMethodPrefix"/>), e.g. TiaJob; they never reach the TIA bridge.
        /// </summary>
        public bool IsDispatcherNative => BridgeMethod.StartsWith(McpToolRegistry.DispatcherMethodPrefix, StringComparison.Ordinal);

        /// <summary>Full description as returned by the <c>help</c> operation (body + optional destructive note + Bridge suffix).</summary>
        public string FullDescription =>
            Description.TrimEnd()
            + (Destructive ? " Destructive operation." : string.Empty)
            + " Bridge: " + BridgeMethod;
    }

    /// <summary>A domain tool exposed via MCP <c>tools/list</c>, bundling related operations.</summary>
    public sealed class McpToolDefinition
    {
        public McpToolDefinition(
            string name,
            string description,
            bool requiresAttachedSession,
            McpToolOperation[] operations)
        {
            Name = name ?? throw new ArgumentNullException(nameof(name));
            Description = description ?? throw new ArgumentNullException(nameof(description));
            RequiresAttachedSession = requiresAttachedSession;
            Operations = operations ?? throw new ArgumentNullException(nameof(operations));
            if (Operations.Length == 0)
            {
                throw new ArgumentException("Tool '" + name + "' has no operations.");
            }
        }

        public string Name { get; }

        /// <summary>Lead sentence(s); session prefix and operation list are appended automatically.</summary>
        public string Description { get; }

        public bool RequiresAttachedSession { get; }

        public McpToolOperation[] Operations { get; }

        public bool HasObjectKind => Operations.Any(o => o.ObjectKind != null);
    }

    /// <summary>
    /// Canonical MCP surface: domain tools with an <c>operation</c> discriminator, generated
    /// <c>tools/list</c> entries (flat schemas: one property per argument key, no top-level oneOf/anyOf/allOf,
    /// which the Anthropic API rejects), the built-in <c>help</c> operation, and <c>tools/call</c> routing to
    /// bridge methods. Single source of truth for tool names, operations, and documentation.
    /// </summary>
    public static partial class McpToolRegistry
    {
        public const string OperationKey = "operation";
        public const string ObjectKindKey = "objectKind";

        /// <summary>Built-in operation of every tool: returns operation docs from the registry without touching TIA.</summary>
        public const string HelpOperation = "help";

        /// <summary>Argument of the <c>help</c> operation naming the operation to document.</summary>
        public const string HelpTopicKey = "topic";

        /// <summary>
        /// Reserved argument of every operation: maximum milliseconds the dispatcher waits before it hands the call over
        /// as a job (TiaJob). Removed before the bridge is called.
        /// </summary>
        public const string WaitKey = "waitMs";

        /// <summary>
        /// Reserved argument of every tool that needs a TIA session: TIA Portal process id the call goes to instead of the
        /// calling client's bound instance (multi-instance work). Consumed by <see cref="TiaSessionRouter"/>.
        /// </summary>
        public const string InstanceKey = TiaSessionRouter.InstanceKey;

        /// <summary>Bridge method prefix of operations handled by the MCP dispatcher instead of the TIA bridge.</summary>
        public const string DispatcherMethodPrefix = "mcp.";

        /// <summary>Upper bound for a published tool description (Claude Code truncates longer descriptions).</summary>
        public const int MaxToolDescriptionLength = 2048;

        private static readonly HashSet<string> ReadOnlyOperationNames = new HashSet<string>(StringComparer.Ordinal)
        {
            "ping", "status", "versionInfo", "info", "list", "get", "getDetails", "getAttributes",
            "explain", "validate", "compare", "preview", "typeBase"
        };

        private static readonly string[] ReadOnlyOperationSuffixes =
        {
            "List", "Get", "Search", "Discover", "IsSet", "IsLoggedOn", "Infos"
        };

        /// <summary>
        /// Name-based classification of operations that only read TIA state (list/get/discover/search...).
        /// Exports, imports, and anything else that writes project data or files are not read-only.
        /// </summary>
        public static bool IsReadOnlyOperationName(string operation)
        {
            if (string.IsNullOrEmpty(operation))
            {
                return false;
            }

            return ReadOnlyOperationNames.Contains(operation)
                || ReadOnlyOperationSuffixes.Any(s => operation.EndsWith(s, StringComparison.Ordinal));
        }

        private static readonly Lazy<IReadOnlyList<McpToolDefinition>> LazyTools =
            new Lazy<IReadOnlyList<McpToolDefinition>>(BuildAllTools);

        public static IReadOnlyList<McpToolDefinition> Tools => LazyTools.Value;

        private static readonly Lazy<Dictionary<string, string>> LazyDisplayNames =
            new Lazy<Dictionary<string, string>>(() =>
            {
                var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var tool in Tools)
                {
                    foreach (var op in tool.Operations)
                    {
                        if (!string.IsNullOrEmpty(op.BridgeMethod) && !names.ContainsKey(op.BridgeMethod))
                        {
                            names[op.BridgeMethod] = tool.Name + "(" + op.Operation
                                + (string.IsNullOrEmpty(op.ObjectKind) ? string.Empty : ", " + op.ObjectKind) + ")";
                        }
                    }
                }

                return names;
            });

        /// <summary>Prose name of a bridge method, e.g. tia.project.compile → TiaProject(compile); unknown names unchanged.</summary>
        public static string DisplayName(string bridgeMethod)
        {
            return string.IsNullOrEmpty(bridgeMethod) || !LazyDisplayNames.Value.TryGetValue(bridgeMethod, out var name)
                ? bridgeMethod
                : name;
        }

        private static IReadOnlyList<McpToolDefinition> BuildAllTools()
        {
            return new[]
            {
                BuildTiaServerTool(),
                BuildTiaInstanceTool(),
                BuildTiaJobTool(),
                BuildTiaBatchTool(),
                BuildTiaProjectTool(),
                BuildTiaProjectSecurityTool(),
                BuildTiaProjectFileTool(),
                BuildTiaStep7ProjectTool(),
                BuildTiaDeviceTool(),
                BuildTiaDeviceItemTool(),
                BuildTiaCaxTool(),
                BuildTiaPlcSoftwareTool(),
                BuildTiaPlcSimTool(),
                BuildTiaPlcOnlineTool(),
                BuildTiaHmiUnifiedTool(),
                BuildTiaHmiClassicTool(),
                BuildTiaLibraryTool(),
                BuildTiaLibraryContentTool(),
                BuildTiaProjectLibraryTool(),
                BuildTiaVersionControlTool(),
                BuildTiaTestSuiteTool(),
                BuildTiaSafetyValidationTool(),
                BuildTiaMultiuserTool(),
                BuildTiaNetworkTool(),
                BuildTiaNetworkSubnetTool(),
                BuildTiaNetworkNodeTool(),
                BuildTiaNetworkIoSystemTool(),
                BuildTiaNetworkProvisionTool(),
                BuildTiaUmacUserTool(),
                BuildTiaUmacRoleTool(),
                BuildTiaUmacRightTool()
            };
        }

        /// <summary>Builds the MCP <c>tools/list</c> payload.</summary>
        public static object[] BuildToolList()
        {
            return Tools.Select(BuildToolListEntry).ToArray();
        }

        /// <summary>
        /// Resolves a <c>tools/call</c> to a bridge method using the <c>operation</c> (and, for tools
        /// with an object kind, the <c>objectKind</c>) argument. The discriminator keys are removed from
        /// <paramref name="arguments"/> on success so only bridge arguments remain.
        /// </summary>
        public static bool TryResolveBridgeMethod(
            string toolName,
            IDictionary<string, string> arguments,
            out string bridgeMethod,
            out string error)
        {
            bridgeMethod = null;
            if (!TryResolveOperation(toolName, arguments, out _, out var match, out error))
            {
                return false;
            }

            bridgeMethod = match.BridgeMethod;
            return true;
        }

        /// <summary>
        /// Same as <see cref="TryResolveBridgeMethod"/> but returns the matched tool and operation definition.
        /// </summary>
        public static bool TryResolveOperation(
            string toolName,
            IDictionary<string, string> arguments,
            out McpToolDefinition resolvedTool,
            out McpToolOperation resolvedOperation,
            out string error)
        {
            resolvedTool = null;
            resolvedOperation = null;
            error = null;

            var tool = Tools.FirstOrDefault(t => string.Equals(t.Name, toolName, StringComparison.OrdinalIgnoreCase));
            if (tool == null)
            {
                error = "Unknown tool: " + toolName + ". Available tools: "
                    + string.Join(", ", Tools.Select(t => t.Name)) + ".";
                return false;
            }

            arguments.TryGetValue(OperationKey, out var operation);
            if (string.IsNullOrWhiteSpace(operation))
            {
                error = tool.Name + " requires the 'operation' argument. Valid operations: "
                    + string.Join(", ", DistinctOperationNames(tool)) + ".";
                return false;
            }

            operation = operation.Trim();
            var candidates = tool.Operations
                .Where(o => string.Equals(o.Operation, operation, StringComparison.OrdinalIgnoreCase))
                .ToArray();
            if (candidates.Length == 0)
            {
                error = tool.Name + ": unknown operation '" + operation + "'. " + DescribeTopicElsewhere(tool, operation)
                    + "Valid operations: " + string.Join(", ", DistinctOperationNames(tool)) + ".";
                return false;
            }

            McpToolOperation match;
            if (candidates.Length == 1 && candidates[0].ObjectKind == null)
            {
                match = candidates[0];
            }
            else
            {
                arguments.TryGetValue(ObjectKindKey, out var objectKind);
                if (string.IsNullOrWhiteSpace(objectKind))
                {
                    error = tool.Name + " operation '" + operation + "' requires the 'objectKind' argument. Valid kinds: "
                        + string.Join(", ", candidates.Select(c => c.ObjectKind)) + "."
                        + DescribeObjectKindFromArguments(candidates, arguments);
                    return false;
                }

                objectKind = objectKind.Trim();
                match = candidates.FirstOrDefault(
                    c => string.Equals(c.ObjectKind, objectKind, StringComparison.OrdinalIgnoreCase));
                if (match == null)
                {
                    error = tool.Name + ": unknown objectKind '" + objectKind + "' for operation '" + operation
                        + "'. Valid kinds: " + string.Join(", ", candidates.Select(c => c.ObjectKind)) + ".";
                    return false;
                }
            }

            arguments.Remove(OperationKey);

            // objectKind routes operations that exist per object family. An operation without a family that declares
            // objectKind itself (TiaProjectFile list and get) keeps it as its own argument.
            if (match.ObjectKind != null
                || !match.Parameters.Any(p => string.Equals(p.Name, ObjectKindKey, StringComparison.Ordinal)))
            {
                arguments.Remove(ObjectKindKey);
            }

            resolvedTool = tool;
            resolvedOperation = match;
            return true;
        }

        /// <summary>
        /// Live test (pump): set without objectKind but with runtimeSetting=... meant objectKind runtimeSetting.
        /// Names the kind when an argument key equals one of the candidate kinds; empty otherwise.
        /// </summary>
        internal static string DescribeObjectKindFromArguments(IEnumerable<McpToolOperation> candidates, IDictionary<string, string> arguments)
        {
            var kind = candidates
                .Select(c => c.ObjectKind)
                .FirstOrDefault(k => k != null && arguments.Keys.Any(a => string.Equals(a, k, StringComparison.OrdinalIgnoreCase)));
            return kind == null
                ? string.Empty
                : " The argument '" + kind + "' looks like the object family: pass objectKind '" + kind + "' (did you mean objectKind="
                    + kind + "?) and name the object with the operation's own parameters.";
        }

        /// <summary>
        /// The objectKind of <paramref name="operation"/> when the tool offers it for exactly one kind (e.g. itemBindTag only
        /// for screen), so a call without objectKind needs no retry; null otherwise.
        /// </summary>
        public static string SingleObjectKind(string toolName, string operation)
        {
            if (string.IsNullOrWhiteSpace(operation))
            {
                return null;
            }

            var tool = Tools.FirstOrDefault(t => string.Equals(t.Name, toolName, StringComparison.OrdinalIgnoreCase));
            var kinds = tool?.Operations
                .Where(o => string.Equals(o.Operation, operation.Trim(), StringComparison.OrdinalIgnoreCase))
                .Select(o => o.ObjectKind)
                .ToArray();
            return kinds != null && kinds.Length == 1 && !string.IsNullOrEmpty(kinds[0]) ? kinds[0] : null;
        }

        /// <summary>
        /// The objectKind a call without objectKind can only mean: the single kind of <paramref name="operation"/> that
        /// documents every given argument, e.g. create with blockType is create/block. Null when no argument
        /// was given, or when none or several kinds fit; every other kind would reject the call for an unknown argument.
        /// </summary>
        public static string ObjectKindFromArguments(string toolName, string operation, IEnumerable<string> argumentNames)
        {
            if (string.IsNullOrWhiteSpace(operation) || argumentNames == null)
            {
                return null;
            }

            var given = argumentNames
                .Where(a => a != OperationKey && a != ObjectKindKey && a != HelpTopicKey && a != WaitKey && a != InstanceKey)
                .ToArray();
            if (given.Length == 0)
            {
                return null;
            }

            var tool = Tools.FirstOrDefault(t => string.Equals(t.Name, toolName, StringComparison.OrdinalIgnoreCase));
            var fitting = tool?.Operations
                .Where(o => string.Equals(o.Operation, operation.Trim(), StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(o.ObjectKind))
                .Where(o => given.All(g => o.Parameters.Any(p => string.Equals(p.Name, g, StringComparison.Ordinal))))
                .Select(o => o.ObjectKind)
                .ToArray();
            return fitting != null && fitting.Length == 1 ? fitting[0] : null;
        }

        private static string[] DistinctOperationNames(McpToolDefinition tool)
        {
            return tool.Operations.Select(o => o.Operation).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        }

        /// <summary>Published tool description: session prefix, lead sentences, operation count, help hint.</summary>
        public static string BuildToolDescription(McpToolDefinition tool)
        {
            var description = tool.Description.TrimEnd()
                + " " + tool.Operations.Length + " operations (see the operation argument; [ro] read-only, [!] destructive). "
                + "Full docs: operation help with topic=<operation>.";
            if (tool.HasObjectKind)
            {
                description += " Requires objectKind (" + string.Join(" | ", DistinctObjectKinds(tool)) + ").";
            }

            if (tool.RequiresAttachedSession)
            {
                description = McpServerInstructions.ToolPrerequisiteAttachedSession + description;
            }

            return description;
        }

        private static object BuildToolListEntry(McpToolDefinition tool)
        {
            var properties = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                [OperationKey] = new
                {
                    type = "string",
                    @enum = DistinctOperationNames(tool).Concat(new[] { HelpOperation }).ToArray(),
                    description = BuildOperationArgumentDescription(tool)
                }
            };

            if (tool.HasObjectKind)
            {
                properties[ObjectKindKey] = new
                {
                    type = "string",
                    @enum = DistinctObjectKinds(tool),
                    description = "Selects the object family the operation acts on (required except for help)."
                };
            }

            foreach (var parameter in BuildParameterUnion(tool))
            {
                properties[parameter.Key] = new { type = "string", description = parameter.Value };
            }

            properties[HelpTopicKey] = new
            {
                type = "string",
                description = "help only: operation to document; omit to list all."
            };

            properties[WaitKey] = new
            {
                type = "string",
                description = "Optional: milliseconds before a running call returns a jobId for TiaJob (default 25000, max 50000)."
            };

            if (tool.RequiresAttachedSession)
            {
                properties[InstanceKey] = new
                {
                    type = "string",
                    description = "Optional TIA process id (TiaInstance(list)) or label; default the instance bound to this client."
                };
            }

            return new
            {
                name = tool.Name,
                description = BuildToolDescription(tool),
                inputSchema = new
                {
                    type = "object",
                    required = new[] { OperationKey },
                    properties,
                    additionalProperties = true
                },
                annotations = new
                {
                    title = tool.Name,
                    readOnlyHint = tool.Operations.All(o => o.ReadOnly),
                    destructiveHint = tool.Operations.Any(o => o.Destructive),
                    idempotentHint = false,
                    openWorldHint = false
                }
            };
        }

        /// <summary>
        /// Compact per-operation index for the <c>operation</c> argument: <c>name[/kind] [ro|!]: summary (req: a, b)</c>.
        /// Object kinds of one operation with the same flags, summary and required keys share one entry
        /// (<c>list/block|tagTable [ro]: enumerate objects</c>).
        /// </summary>
        internal static string BuildOperationArgumentDescription(McpToolDefinition tool)
        {
            var order = new List<string>();
            var kindsByEntry = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var op in tool.Operations)
            {
                var tail = string.Empty;
                if (op.ReadOnly)
                {
                    tail += " [ro]";
                }
                else if (op.Destructive)
                {
                    tail += " [!]";
                }

                tail += ": " + op.Summary;
                if (op.Required.Length > 0)
                {
                    tail += " (req: " + string.Join(", ", op.Required) + ")";
                }

                var key = op.Operation + "\u0001" + tail;
                if (!kindsByEntry.TryGetValue(key, out var kinds))
                {
                    kinds = new List<string>();
                    kindsByEntry[key] = kinds;
                    order.Add(key);
                }

                if (op.ObjectKind != null)
                {
                    kinds.Add(op.ObjectKind);
                }
            }

            var entries = order.Select(key =>
            {
                var separator = key.IndexOf('\u0001');
                var kinds = kindsByEntry[key];
                var label = key.Substring(0, separator);
                if (kinds.Count > 0)
                {
                    label += "/" + string.Join("|", kinds);
                }

                return label + key.Substring(separator + 1);
            });

            return "Selects the action. help: full docs of one operation (topic). " + string.Join("; ", entries) + ".";
        }

        /// <summary>
        /// Arguments (tool.argument) whose accepted values or meaning differ between operations. The published schema
        /// lists their description per operation; for all others the description of the first operation is enough and
        /// help holds the rest, because listing every variant would add 30,000 characters to tools/list.
        /// </summary>
        private static readonly HashSet<string> DescribedPerOperation = new HashSet<string>(StringComparer.Ordinal)
        {
            "TiaDevice.dryRun",
            "TiaHmiUnified.detail",
            "TiaPlcOnline.block",
            "TiaPlcOnline.detail",
            "TiaPlcOnline.name",
            "TiaPlcOnline.variables",
            "TiaPlcSoftware.dryRun",
            "TiaPlcSoftware.members",
            "TiaPlcSoftware.textLists"
        };

        /// <summary>
        /// Union of all argument keys of a tool's operations. Each key keeps the description of its first
        /// operation (<see cref="DescribedPerOperation"/>: one per operation); keys not shared by every operation name
        /// the operations that use (or do not use) them.
        /// </summary>
        private static IEnumerable<KeyValuePair<string, string>> BuildParameterUnion(McpToolDefinition tool)
        {
            var order = new List<string>();
            var descriptions = new Dictionary<string, string>(StringComparer.Ordinal);
            var users = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var op in tool.Operations)
            {
                foreach (var parameter in op.Parameters)
                {
                    if (!descriptions.ContainsKey(parameter.Name))
                    {
                        order.Add(parameter.Name);
                        descriptions[parameter.Name] = parameter.Description.TrimEnd();
                        users[parameter.Name] = new List<string>();
                    }

                    users[parameter.Name].Add(OperationLabel(op));
                }
            }

            var allLabels = tool.Operations.Select(OperationLabel).ToArray();
            foreach (var name in order)
            {
                if (DescribedPerOperation.Contains(tool.Name + "." + name))
                {
                    yield return new KeyValuePair<string, string>(name, DescribePerOperation(tool, name));
                    continue;
                }

                var used = users[name];
                var unused = allLabels.Except(used, StringComparer.Ordinal).ToArray();
                var description = descriptions[name];
                if (unused.Length > 0)
                {
                    description += used.Count <= unused.Length
                        ? " Used by: " + CompactOperationLabels(tool, used) + "."
                        : " Used by all operations except: " + CompactOperationLabels(tool, unused) + ".";
                }

                yield return new KeyValuePair<string, string>(name, description);
            }
        }

        /// <summary>One description per operation, operations with the same text together: <c>blocks: ... tags: ...</c>.</summary>
        private static string DescribePerOperation(McpToolDefinition tool, string name)
        {
            var variants = tool.Operations
                .SelectMany(op => op.Parameters
                    .Where(p => string.Equals(p.Name, name, StringComparison.Ordinal))
                    .Select(p => new { Label = OperationLabel(op), Text = p.Description.Trim() }))
                .GroupBy(v => v.Text, StringComparer.Ordinal);
            return string.Join(" ", variants.Select(v => CompactOperationLabels(tool, v.Select(x => x.Label)) + ": " + v.Key));
        }

        /// <summary>
        /// Shortens a list of operation labels for the published schema: labels of one operation name are merged
        /// (<c>export/block, export/type</c> becomes <c>export/block|type</c>), and an operation listed for every
        /// object kind it exists for keeps only its name (<c>export</c>). The order of first appearance is kept.
        /// </summary>
        internal static string CompactOperationLabels(McpToolDefinition tool, IEnumerable<string> labels)
        {
            var order = new List<string>();
            var kindsByOperation = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (var label in labels)
            {
                var slash = label.IndexOf('/');
                var operation = slash < 0 ? label : label.Substring(0, slash);
                if (!kindsByOperation.TryGetValue(operation, out var kinds))
                {
                    kinds = new List<string>();
                    kindsByOperation[operation] = kinds;
                    order.Add(operation);
                }

                if (slash >= 0)
                {
                    kinds.Add(label.Substring(slash + 1));
                }
            }

            return string.Join(", ", order.Select(operation =>
            {
                var kinds = kindsByOperation[operation];
                if (kinds.Count == 0)
                {
                    return operation;
                }

                var allKinds = tool.Operations
                    .Where(o => o.ObjectKind != null && string.Equals(o.Operation, operation, StringComparison.Ordinal))
                    .Select(o => o.ObjectKind)
                    .Distinct(StringComparer.Ordinal)
                    .Count();
                return kinds.Distinct(StringComparer.Ordinal).Count() == allKinds
                    ? operation
                    : operation + "/" + string.Join("|", kinds.Distinct(StringComparer.Ordinal));
            }));
        }

        private static string OperationLabel(McpToolOperation op)
        {
            return op.ObjectKind == null ? op.Operation : op.Operation + "/" + op.ObjectKind;
        }

        private static string[] DistinctObjectKinds(McpToolDefinition tool)
        {
            return tool.Operations
                .Where(o => o.ObjectKind != null)
                .Select(o => o.ObjectKind)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }

        /// <summary>
        /// Handles the built-in <c>help</c> operation. Returns <c>false</c> when the call is not a help request
        /// (or the tool is unknown), so the caller continues with <see cref="TryResolveBridgeMethod"/>.
        /// </summary>
        public static bool TryBuildHelp(string toolName, IDictionary<string, string> arguments, out object help)
        {
            help = null;
            if (arguments == null
                || !arguments.TryGetValue(OperationKey, out var operation)
                || !string.Equals(operation?.Trim(), HelpOperation, StringComparison.OrdinalIgnoreCase))
            {
                return false;
            }

            var tool = Tools.FirstOrDefault(t => string.Equals(t.Name, toolName, StringComparison.OrdinalIgnoreCase));
            if (tool == null)
            {
                return false;
            }

            arguments.TryGetValue(HelpTopicKey, out var topic);
            arguments.TryGetValue(ObjectKindKey, out var objectKind);
            topic = topic?.Trim();
            objectKind = objectKind?.Trim();

            // The operation schema lists objectKind operations as "create/analogAlarm"; accept that notation as topic.
            var slash = topic?.IndexOf('/') ?? -1;
            if (slash > 0 && slash < topic.Length - 1)
            {
                var kindFromTopic = topic.Substring(slash + 1).Trim();
                if (string.IsNullOrEmpty(objectKind) || string.Equals(objectKind, kindFromTopic, StringComparison.OrdinalIgnoreCase))
                {
                    objectKind = kindFromTopic;
                    topic = topic.Substring(0, slash).Trim();
                }
            }

            // Guide topics (help topic directVsXml) are documents, not operations.
            var guide = McpHelpGuides.TryGet(tool.Name, topic);
            if (guide != null)
            {
                help = guide;
                return true;
            }

            // A topic that names an objectKind instead of an operation (help topic discreteAlarm) lists the
            // operations of that kind.
            if (!string.IsNullOrEmpty(topic)
                && !tool.Operations.Any(o => string.Equals(o.Operation, topic, StringComparison.OrdinalIgnoreCase)))
            {
                var kindTopic = DistinctObjectKinds(tool)
                    .FirstOrDefault(k => string.Equals(k, topic, StringComparison.OrdinalIgnoreCase));
                if (kindTopic != null
                    && (string.IsNullOrEmpty(objectKind) || string.Equals(objectKind, kindTopic, StringComparison.OrdinalIgnoreCase)))
                {
                    objectKind = kindTopic;
                    topic = null;
                }
            }

            if (string.IsNullOrEmpty(topic))
            {
                help = new
                {
                    tool = tool.Name,
                    description = BuildToolDescription(tool),
                    hint = "Call operation help with topic=<operation> (and objectKind) for full docs and parameters.",
                    guides = McpHelpGuides.TopicsFor(tool.Name).Count > 0 ? McpHelpGuides.TopicsFor(tool.Name) : null,
                    operations = tool.Operations
                        .Where(o => string.IsNullOrEmpty(objectKind)
                            || string.Equals(o.ObjectKind, objectKind, StringComparison.OrdinalIgnoreCase))
                        .Select(o => new
                        {
                            operation = o.Operation,
                            objectKind = o.ObjectKind,
                            summary = o.Summary,
                            readOnly = o.ReadOnly,
                            destructive = o.Destructive,
                            required = o.Required
                        })
                        .ToArray()
                };
                return true;
            }

            var matches = tool.Operations
                .Where(o => string.Equals(o.Operation, topic, StringComparison.OrdinalIgnoreCase))
                .Where(o => string.IsNullOrEmpty(objectKind)
                    || string.Equals(o.ObjectKind, objectKind, StringComparison.OrdinalIgnoreCase))
                .Select(o => new
                {
                    operation = o.Operation,
                    objectKind = o.ObjectKind,
                    summary = o.Summary,
                    description = o.FullDescription,
                    versions = TiaVersionCapabilities.DescribeAvailability(o.BridgeMethod) ?? "Works with every supported TIA Portal version (V19, V20, V21).",
                    readOnly = o.ReadOnly,
                    destructive = o.Destructive,
                    required = o.Required,
                    parameters = o.Parameters.ToDictionary(p => p.Name, p => p.Description, StringComparer.Ordinal)
                })
                .ToArray();
            if (matches.Length == 0)
            {
                var kindsForTopic = tool.Operations
                    .Where(o => string.Equals(o.Operation, topic, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(o.ObjectKind))
                    .Select(o => o.ObjectKind)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .ToArray();
                throw new McpToolInvocationException(
                    tool.Name + ": unknown help topic '" + topic + "'"
                    + (string.IsNullOrEmpty(objectKind) ? string.Empty : " for objectKind '" + objectKind + "'")
                    + (kindsForTopic.Length > 0
                        ? ". '" + topic + "' exists for objectKind " + string.Join(", ", kindsForTopic)
                            + "; pass topic '" + topic + "' with objectKind (or topic '" + topic + "/" + kindsForTopic[0] + "')."
                        : ". " + DescribeTopicElsewhere(tool, topic) + "Valid operations: " + string.Join(", ", DistinctOperationNames(tool)) + "."));
            }

            help = new { tool = tool.Name, operations = matches };
            return true;
        }

        /// <summary>
        /// Points a help topic that belongs to another tool to that tool (live test: TiaServer help topic
        /// TiaJob, TiaProject help topic plcMasterSecretUnprotect); empty when no other tool knows the topic.
        /// </summary>
        internal static string DescribeTopicElsewhere(McpToolDefinition tool, string topic)
        {
            if (string.IsNullOrWhiteSpace(topic))
            {
                return string.Empty;
            }

            var namedTool = Tools.FirstOrDefault(t => !ReferenceEquals(t, tool) && string.Equals(t.Name, topic, StringComparison.OrdinalIgnoreCase));
            if (namedTool != null)
            {
                return "'" + topic + "' is a tool, not an operation of " + tool.Name + ": call " + namedTool.Name
                    + " with operation help (operations: " + string.Join(", ", DistinctOperationNames(namedTool)) + "). ";
            }

            var owners = Tools
                .Where(t => !ReferenceEquals(t, tool)
                    && t.Operations.Any(o => string.Equals(o.Operation, topic, StringComparison.OrdinalIgnoreCase)))
                .Select(t => t.Name)
                .ToArray();
            if (owners.Length > 0)
            {
                return "'" + topic + "' is an operation of " + string.Join(", ", owners) + ": call " + owners[0]
                    + " with operation help and topic=" + topic + ". ";
            }

            return string.Empty;
        }

        private static McpToolParameter Param(string name, string description)
        {
            return new McpToolParameter(name, description);
        }

        private static McpToolOperation Op(
            string operation,
            string bridgeMethod,
            string summary,
            string description,
            string[] required,
            params McpToolParameter[] parameters)
        {
            return new McpToolOperation(operation, null, bridgeMethod, summary, description, required, parameters, destructive: false);
        }

        /// <summary>Operation that leaves TIA state unchanged although its name is not read-only (e.g. exports to files).</summary>
        private static McpToolOperation ReadOnlyOp(
            string operation,
            string bridgeMethod,
            string summary,
            string description,
            string[] required,
            params McpToolParameter[] parameters)
        {
            return new McpToolOperation(operation, null, bridgeMethod, summary, description, required, parameters, destructive: false, readOnly: true);
        }

        private static McpToolOperation DestructiveOp(
            string operation,
            string bridgeMethod,
            string summary,
            string description,
            string[] required,
            params McpToolParameter[] parameters)
        {
            return new McpToolOperation(operation, null, bridgeMethod, summary, description, required, parameters, destructive: true);
        }

        private static McpToolOperation KindOp(
            string operation,
            string objectKind,
            string bridgeMethod,
            string summary,
            string description,
            string[] required,
            McpToolParameter[] parameters,
            bool destructive = false,
            bool? readOnly = null)
        {
            return new McpToolOperation(operation, objectKind, bridgeMethod, summary, description, required, parameters, destructive, readOnly);
        }

        private static string[] Req(params string[] names)
        {
            return names;
        }
    }
}
