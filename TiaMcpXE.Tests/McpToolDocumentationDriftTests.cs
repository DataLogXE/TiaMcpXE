// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Drift checks: the published tool documentation must match what <see cref="TiaBridgeService"/> actually consumes.
    /// </summary>
    [TestClass]
    public sealed class McpToolDocumentationDriftTests
    {
        private static string _bridgeServiceSource;
        private static HashSet<string> _allConsumedKeys;
        private static IReadOnlyDictionary<string, string> _handlerBlocks;

        /// <summary>Handler blocks that forward the whole args object to helpers reading further keys.</summary>
        private static readonly Regex BareArgsForwarding = new Regex(@"\bargs\s*[,)]", RegexOptions.Compiled);

        /// <summary>Helper methods called from handler blocks and the argument keys they consume.</summary>
        private static readonly Dictionary<string, string[]> HelperKeyExpansion = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["ResolveGlobalLibraryKey"] = new[] { "library", "libraryPath", "path", "name" },
            ["WithSummaryOnly(args"] = new[] { "summaryOnly" }
        };

        /// <summary>Parameters TiaSessionRouter reads before it forwards the call to the session's bridge handler.</summary>
        private static readonly Dictionary<string, string[]> RouterConsumedKeys = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            ["tia.instance.attach"] = new[] { "label" },
            ["tia.instance.start"] = new[] { "label", "version" },
            ["tia.instance.release"] = new[] { "save" }
        };

        /// <summary>
        /// Legacy alias keys that start an extraction chain only due to source formatting
        /// (documented canonical keys exist for the same value).
        /// </summary>
        private static readonly HashSet<string> KnownChainStartAliases = new HashSet<string>(StringComparer.Ordinal)
        {
            // tia.library.retrieve: continuation line of "args.AsBool("upgrade") || string.Equals(args.Get("retrieveWithUpgrade"...
            "retrieveWithUpgrade",
            // tia.network.iosystem.create reads ioSystemName first; the documented canonical key across all
            // IO-system operations is ioSystem, which the handler accepts as fallback.
            "ioSystemName"
        };

        [ClassInitialize]
        public static void LoadSources(TestContext _)
        {
            _bridgeServiceSource = File.ReadAllText(RepositorySource.BridgeServicePath);
            var passwordPolicySource = File.ReadAllText(RepositorySource.PasswordPolicyOperationsPath);

            var hardwareFeatureSource = File.ReadAllText(RepositorySource.HardwareFeatureOperationsPath);
            var plcFeatureSource = File.ReadAllText(RepositorySource.PlcFeatureOperationsPath);
            var hmiClassicSource = File.ReadAllText(RepositorySource.HmiClassicOperationsPath);
            var versionControlSource = File.ReadAllText(RepositorySource.VersionControlOperationsPath);
            var testSuiteSource = File.ReadAllText(RepositorySource.TestSuiteOperationsPath);
            var safetyValidationSource = File.ReadAllText(RepositorySource.SafetyValidationOperationsPath);
            var centralUserSource = File.ReadAllText(RepositorySource.CentralUserOperationsPath);
            var sessionRouterSource = File.ReadAllText(RepositorySource.SessionRouterPath);
            var plcSimSource = File.ReadAllText(RepositorySource.PlcSimRuntimePath);
            var projectFileSource = File.ReadAllText(RepositorySource.ProjectFileOperationsPath);
            var plcOnlineSource = File.ReadAllText(RepositorySource.PlcOnlineOperationsPath);
            var step7ProjectSource = File.ReadAllText(RepositorySource.Step7ProjectOperationsPath);
            // The object selector of the marking operations (objects, tagTable) lives in the .Model partial.
            var multiuserSource = File.ReadAllText(RepositorySource.MultiuserOperationsPath)
                + File.ReadAllText(RepositorySource.MultiuserOperationsPath.Replace(".cs", ".Model.cs"));

            _allConsumedKeys = RepositorySource.ExtractArgumentKeys(_bridgeServiceSource);
            _allConsumedKeys.UnionWith(RepositorySource.ExtractArgumentKeys(passwordPolicySource));
            _allConsumedKeys.UnionWith(RepositorySource.ExtractArgumentKeys(hardwareFeatureSource));
            _allConsumedKeys.UnionWith(RepositorySource.ExtractArgumentKeys(plcFeatureSource));
            _allConsumedKeys.UnionWith(RepositorySource.ExtractArgumentKeys(hmiClassicSource));
            _allConsumedKeys.UnionWith(RepositorySource.ExtractArgumentKeys(versionControlSource));
            _allConsumedKeys.UnionWith(RepositorySource.ExtractArgumentKeys(testSuiteSource));
            _allConsumedKeys.UnionWith(RepositorySource.ExtractArgumentKeys(safetyValidationSource));
            _allConsumedKeys.UnionWith(RepositorySource.ExtractArgumentKeys(centralUserSource));
            _allConsumedKeys.UnionWith(RepositorySource.ExtractArgumentKeys(sessionRouterSource));
            _allConsumedKeys.UnionWith(RepositorySource.ExtractArgumentKeys(plcSimSource));
            _allConsumedKeys.UnionWith(RepositorySource.ExtractArgumentKeys(projectFileSource));
            _allConsumedKeys.UnionWith(RepositorySource.ExtractArgumentKeys(plcOnlineSource));
            _allConsumedKeys.UnionWith(RepositorySource.ExtractArgumentKeys(step7ProjectSource));
            _allConsumedKeys.Add("password"); // TiaPlcOnlineOperations reads it untrimmed with TryGetRaw
            _allConsumedKeys.UnionWith(RepositorySource.ExtractArgumentKeys(multiuserSource));

            // TiaBridgeService forwards every tia.hw.* method to the switch in TiaOpennessHardwareFeatureOperations
            // and every tia.project.plc.feature.* method to the switch in TiaOpennessPlcSoftwareOperations.Features,
            // every tia.project.hmi_classic.* method to the switch in TiaOpennessHmiClassicOperations.
            // The multi-client TiaInstance operations (use, acquire, lock, unlock) live in the switch of TiaSessionRouter.
            var blocks = new Dictionary<string, string>(
                (IDictionary<string, string>)RepositorySource.SplitBridgeServiceHandlerBlocks(_bridgeServiceSource),
                StringComparer.OrdinalIgnoreCase);
            foreach (var pair in RepositorySource.SplitSwitchHandlerBlocks(sessionRouterSource))
            {
                if (!blocks.ContainsKey(pair.Key))
                {
                    blocks[pair.Key] = pair.Value;
                }
            }

            foreach (var source in new[] { hardwareFeatureSource, plcFeatureSource, hmiClassicSource, versionControlSource, testSuiteSource, safetyValidationSource, centralUserSource, plcSimSource, projectFileSource, plcOnlineSource, step7ProjectSource, multiuserSource })
            {
                foreach (var pair in RepositorySource.SplitSwitchHandlerBlocks(source))
                {
                    blocks[pair.Key] = pair.Value;
                }
            }

            _handlerBlocks = blocks;
        }

        [TestMethod]
        public void EveryBridgeMethodHasAHandlerInTiaBridgeService()
        {
            var missing = AllOperations()
                .Where(x => !_handlerBlocks.ContainsKey(x.Operation.BridgeMethod))
                .Select(x => x.Tool.Name + "(" + x.Operation.Operation + ") -> " + x.Operation.BridgeMethod)
                .ToArray();
            Assert.AreEqual(
                0,
                missing.Length,
                "Bridge methods without handler in TiaBridgeService: " + string.Join("; ", missing));
        }

        [TestMethod]
        public void EveryDocumentedParameterIsConsumedSomewhereByTheBridge()
        {
            var offenders = new List<string>();
            foreach (var (tool, op) in AllOperations())
            {
                foreach (var parameter in op.Parameters)
                {
                    if (!_allConsumedKeys.Contains(parameter.Name))
                    {
                        offenders.Add(tool.Name + "(" + op.Operation + "): parameter '" + parameter.Name + "'");
                    }
                }
            }

            Assert.AreEqual(
                0,
                offenders.Count,
                "Documented parameters never read by the bridge (typo or stale doc): " + string.Join("; ", offenders));
        }

        [TestMethod]
        public void EveryDocumentedParameterIsConsumedByItsOwnHandlerBlock()
        {
            var offenders = new List<string>();
            foreach (var (tool, op) in AllOperations())
            {
                if (!_handlerBlocks.TryGetValue(op.BridgeMethod, out var block))
                {
                    continue; // covered by EveryBridgeMethodHasAHandlerInTiaBridgeService
                }

                var blockKeys = RepositorySource.ExtractArgumentKeys(block);
                foreach (var expansion in HelperKeyExpansion)
                {
                    if (block.Contains(expansion.Key))
                    {
                        blockKeys.UnionWith(expansion.Value);
                    }
                }

                // Blocks forwarding the whole args object may read further keys in helpers or operation classes;
                // those keys are still covered by the repository-wide check above.
                var forwardsArgs = BareArgsForwarding.IsMatch(block);
                if (RouterConsumedKeys.TryGetValue(op.BridgeMethod, out var routerKeys))
                {
                    blockKeys.UnionWith(routerKeys);
                }

                // TiaBridgeService.ExecuteWithContentHashGuard reads expectedContentHash before every TiaPlcSoftware write
                // of a hashable kind.
                if (TiaOpennessPlcSoftwareOperations.ContentHashKindOfMethod(op.BridgeMethod) != null)
                {
                    blockKeys.Add("expectedContentHash");
                }

                // TiaBridgeService.ExecuteInstanceMethodCore reads unit for the operations on the content of a software unit.
                if (TiaOpennessPlcSoftwareOperations.SupportsUnitScope(op.BridgeMethod))
                {
                    blockKeys.Add("unit");
                }

                // TiaProjectFileOperations.ExecuteAsync reads the parameters all its operations share after the switch.
                if (op.BridgeMethod.StartsWith(TiaProjectFileOperations.MethodPrefix, StringComparison.Ordinal))
                {
                    blockKeys.UnionWith(new[] { "path", "saveFirst", "timeoutSeconds", "allowUnknownVersion" });
                }

                // TiaPlcOnlineOperations.ExecuteAsync reads the connection parameters and the time limit after the switch.
                if (op.BridgeMethod.StartsWith(TiaPlcOnlineOperations.MethodPrefix, StringComparison.Ordinal))
                {
                    blockKeys.UnionWith(new[] { "host", "port", "password", "userName", "requestTimeoutSeconds", "timeoutSeconds", "protocol", "rack", "slot" });
                }

                // TiaStep7ProjectOperations.ExecuteAsync reads the path and the time limit after the switch.
                if (op.BridgeMethod.StartsWith(TiaStep7ProjectOperations.MethodPrefix, StringComparison.Ordinal))
                {
                    blockKeys.UnionWith(new[] { "path", "timeoutSeconds" });
                }

                foreach (var parameter in op.Parameters)
                {
                    if (blockKeys.Contains(parameter.Name))
                    {
                        continue;
                    }

                    if (forwardsArgs)
                    {
                        continue;
                    }

                    offenders.Add(tool.Name + "(" + op.Operation + "): parameter '" + parameter.Name
                        + "' not consumed by handler of " + op.BridgeMethod);
                }
            }

            Assert.AreEqual(0, offenders.Count, string.Join("; ", offenders));
        }

        [TestMethod]
        public void HandlerPrimaryKeysAreDocumented()
        {
            // For each handler block, the first key of every args.Get(...) ?? args.Get(...) chain is the canonical key
            // and must be documented on the operation; later keys in a chain are undocumented legacy aliases.
            var chainPattern = new Regex(
                @"args\.(?:Get|AsInt|AsBool|HasArgument)\(""(?<key>[^""]+)""",
                RegexOptions.Compiled);

            var offenders = new List<string>();
            foreach (var (tool, op) in AllOperations())
            {
                if (!_handlerBlocks.TryGetValue(op.BridgeMethod, out var block))
                {
                    continue;
                }

                var documented = new HashSet<string>(op.Parameters.Select(p => p.Name), StringComparer.OrdinalIgnoreCase);
                foreach (var line in block.Split('\n'))
                {
                    var matches = chainPattern.Matches(line);
                    if (matches.Count == 0)
                    {
                        continue;
                    }

                    // Only the first key on the line is canonical; ?? fallbacks on the same line are aliases.
                    var primary = matches[0].Groups["key"].Value;
                    // Alias assignments in follow-up statements (single Get re-assigned after a null check, e.g.
                    // newName = args.Get("deviceName", null);) are legacy aliases, not canonical keys.
                    var trimmed = line.TrimStart();
                    var isAliasFallbackLine =
                        (trimmed.Contains("= args.Get(") && !trimmed.StartsWith("var ", StringComparison.Ordinal) && !trimmed.Contains("??"))
                        || trimmed.StartsWith("?? args.", StringComparison.Ordinal)
                        || trimmed.StartsWith("&& ", StringComparison.Ordinal)
                        || trimmed.StartsWith("|| ", StringComparison.Ordinal)
                        || KnownChainStartAliases.Contains(primary);
                    if (isAliasFallbackLine)
                    {
                        continue;
                    }

                    if (!documented.Contains(primary))
                    {
                        offenders.Add(tool.Name + "(" + op.Operation + "): handler reads undocumented canonical key '"
                            + primary + "' (" + op.BridgeMethod + ")");
                    }
                }
            }

            // Deduplicate (same key can occur on several lines).
            var distinct = offenders.Distinct().ToArray();
            Assert.AreEqual(0, distinct.Length, string.Join("; ", distinct));
        }

        private static IEnumerable<(McpToolDefinition Tool, McpToolOperation Operation)> AllOperations()
        {
            // Dispatcher-native operations (TiaJob) are answered by the MCP dispatcher, not by TiaBridgeService.
            return McpToolRegistry.Tools.SelectMany(t => t.Operations.Where(o => !o.IsDispatcherNative).Select(o => (t, o)));
        }
    }
}
