// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>One TIA Portal version in the capability table of the server window.</summary>
    public sealed class TiaVersionCapabilityColumn
    {
        public TiaVersionCapabilityColumn(string version, IReadOnlyList<string> missing, string error)
            : this(version, missing, error, missing != null)
        {
        }

        public TiaVersionCapabilityColumn(string version, IReadOnlyList<string> missing, string error, bool probed, bool installed = true)
        {
            Version = version;
            Missing = missing;
            Error = error;
            Probed = probed && missing != null;
            Installed = installed;
        }

        public string Version { get; }

        /// <summary>Ids of the features this version lacks; null when it could not be checked (see <see cref="Error"/>).</summary>
        public IReadOnlyList<string> Missing { get; }

        /// <summary>Why the Openness of this version could not be probed; null when it was probed or is not installed.</summary>
        public string Error { get; }

        /// <summary>
        /// True when <see cref="Missing"/> was probed just now against the installed Openness; false when it comes from the
        /// stored measurement (<see cref="TiaVersionCapabilities.ReferenceMissing"/>).
        /// </summary>
        public bool Probed { get; }

        /// <summary>False for a supported version that is not installed on this PC.</summary>
        public bool Installed { get; }
    }

    /// <summary>
    /// What the server can do with the Openness API of one TIA Portal version (requirement: every
    /// version says what it can do). Every tool and operation works in every supported version except the features below;
    /// each feature names the Openness type or member it needs, so the result for an instance is measured against the
    /// Openness it loaded, not assumed. <see cref="Since"/> records the measurement against the installed V19, V20 and V21;
    /// the live test <c>TiaVersionCapabilitiesLiveTests</c> checks both against every installed version and
    /// fails when the code uses a version-dependent Openness type that no feature covers.
    /// </summary>
    public static class TiaVersionCapabilities
    {
        /// <summary>One version-dependent feature: the operations (or the part of them in <see cref="Scope"/>) that need it.</summary>
        public sealed class Feature
        {
            public Feature(string id, string description, int since, string typeName, string memberName, string scope, params string[] methods)
            {
                Id = id;
                Description = description;
                Since = since;
                TypeName = typeName;
                MemberName = memberName;
                Scope = scope;
                Methods = methods;
            }

            public string Id { get; }

            /// <summary>What the feature offers, in one English sentence.</summary>
            public string Description { get; }

            /// <summary>First TIA Portal major version whose Openness offers it (measured).</summary>
            public int Since { get; }

            /// <summary>Openness type the feature needs; null for a rule that only depends on the version.</summary>
            public string TypeName { get; }

            /// <summary>Further Openness types the same operations use (probed like <see cref="TypeName"/>).</summary>
            public IReadOnlyList<string> CompanionTypeNames { get; set; } = Array.Empty<string>();

            /// <summary>Member of <see cref="TypeName"/> the feature needs, or null when the type is enough.</summary>
            public string MemberName { get; }

            /// <summary>The part of the operations that needs the feature; null when the whole operation needs it.</summary>
            public string Scope { get; }

            /// <summary>Bridge methods of the affected operations.</summary>
            public IReadOnlyList<string> Methods { get; }

            public string SinceLabel => "V" + Since.ToString(CultureInfo.InvariantCulture);
        }

        private const string Blocks = "tia.project.plc.block.";
        private const string Types = "tia.project.plc.type.";
        private const string TestSuite = "tia.project.testsuite.";
        private const string SafetyValidation = TiaOpennessSafetyValidationOperations.MethodPrefix;

        public static IReadOnlyList<Feature> Features { get; } = new[]
        {
            new Feature(
                "dataBlockSnapshots",
                "Snapshots of data block actual values and loading snapshots or start values as actual values (ValueService).",
                21, "Siemens.Engineering.SW.Blocks.Interface.ValueService", null, null,
                "tia.project.plc.feature.snapshot.create", "tia.project.plc.feature.snapshot.load", "tia.project.plc.feature.start_values.load"),
            new Feature(
                "blockWriteProtection",
                "Write protection of PLC blocks (PlcBlockWriteProtectionProvider).",
                21, "Siemens.Engineering.SW.Blocks.PlcBlockWriteProtectionProvider", null,
                "write protection only; know-how protection works in every version",
                Blocks + "protection"),
            new Feature(
                "plcSimulationSettings",
                "PLC simulation settings of a device (PlcSimulationSettingsProvider).",
                21, "Siemens.Engineering.SW.PlcSimulationSettingsProvider", null,
                "virtual PLC settings and settings per device only; the simulation support of the project works in every version",
                "tia.project.device.plc_simulation.set")
            {
                CompanionTypeNames = new[] { "Siemens.Engineering.SW.VirtualPlcSettingsProvider" }
            },
            new Feature(
                "communicationConnections",
                "Hardware communication connections and integrated HMI connections (HW CommunicationManagement).",
                21, "Siemens.Engineering.HW.Features.CommunicationManagement", null, null,
                "tia.hw.connection.list", "tia.hw.connection.create", "tia.hw.connection.set", "tia.hw.connection.delete",
                "tia.network.hmi_connection.integrate")
            {
                CompanionTypeNames = new[] { "Siemens.Engineering.HW.CommunicationConnections.HmiConnection" }
            },
            new Feature(
                "blockTitleComment",
                "Block title and block comment as Openness attributes (PlcBlock.Title, PlcBlock.Comment).",
                21, "Siemens.Engineering.SW.Blocks.PlcBlock", "Title",
                "block title and comment only; tag comments work in every version",
                Blocks + "text.set"),
            new Feature(
                "simaticSdDocuments",
                "SIMATIC SD documents: blocks and PLC data types as SD text (ExportAsDocuments, ImportFromDocuments).",
                20, "Siemens.Engineering.SW.Blocks.PlcBlockComposition", "ImportFromDocuments", null,
                Blocks + "document.export", Blocks + "document.get", Blocks + "document.write", Blocks + "document.import",
                Blocks + "network.get", Blocks + "network.write",
                Types + "document.export", Types + "document.get", Types + "document.write", Types + "document.import"),
            new Feature(
                "libraryTypesFromDocuments",
                "Library types created from SIMATIC SD documents (CreateFromDocuments with LibraryImportOptions).",
                20, "Siemens.Engineering.Library.LibraryImportOptions", null, null,
                "tia.library.type.create_from_document", "tia.project.library.type.create_from_document",
                "tia.project.library.type.create_from_block")
            {
                CompanionTypeNames = new[] { "Siemens.Engineering.Library.Types.CreateOptions" }
            },
            new Feature(
                "expressionDynamizations",
                "Expression and tag parameter dynamizations of WinCC Unified screen items.",
                20, "Siemens.Engineering.HmiUnified.UI.Dynamization.ExpressionDynamization", null,
                "Expression and TagParameter dynamizations are skipped with a warning; everything else is imported",
                "tia.project.hmi_unified.screen.import_xml", "tia.project.hmi_unified.screen.faceplate_interface_copy")
            {
                CompanionTypeNames = new[] { "Siemens.Engineering.HmiUnified.UI.Dynamization.TagParameterDynamization" }
            },
            new Feature(
                "multiuserServerGroups",
                "Multiuser project server groups (ProjectServer.GetProjectServerGroups, ProjectServerGroup).",
                20, "Siemens.Engineering.Multiuser.ProjectServerGroup", null,
                "server groups only (groupList, and the group argument of projectList and projectAdd); the server itself works in every version",
                "tia.multiuser.group.list", "tia.multiuser.project.list", "tia.multiuser.project.add"),
            new Feature(
                "multiuserMarkObjects",
                "Marking and unmarking objects of a Multiuser local session (MarkingService.MarkObjects, UnmarkObjects, IsMarkable).",
                20, "Siemens.Engineering.Multiuser.MarkingService", "MarkObjects", null,
                "tia.multiuser.marking.mark", "tia.multiuser.marking.unmark"),
            new Feature(
                "alarmTextParameterFields",
                "Parameter fields ({param1}) in WinCC Unified alarm texts (V19 rejects even the markup its own editor writes).",
                20, null, null,
                "alarm texts with parameter fields only; plain alarm texts work in every version",
                "tia.project.hmi_unified.discrete_alarm.create", "tia.project.hmi_unified.discrete_alarm.set",
                "tia.project.hmi_unified.analog_alarm.create", "tia.project.hmi_unified.analog_alarm.set"),
            new Feature(
                "applicationTestSets",
                "Application test sets of TIA Portal Test Suite Advanced (ApplicationTestSet, .ttst files).",
                20, "Siemens.Engineering.TestSuite.ApplicationTest.ApplicationTestSet", null,
                "objectType testSet only; rule sets and test cases work in every version",
                TestSuite + "get", TestSuite + "import", TestSuite + "rename", TestSuite + "delete", TestSuite + "show",
                TestSuite + "run"),
            new Feature(
                "systemTestDeleteRename",
                "Deleting and renaming system tests of TIA Portal Test Suite Advanced (SystemTestCase.Delete).",
                20, "Siemens.Engineering.TestSuite.SystemTest.SystemTestCase", "Delete",
                "objectType systemTest only; setting its name ends the TIA Portal V19 process",
                TestSuite + "rename", TestSuite + "delete"),
            new Feature(
                "safetyValidationAssistant",
                "Safety Validation Assistant: safety activation tests (SafetyValidationAssistant).",
                21, "Siemens.Engineering.SafetyValidation.SafetyValidationAssistant", null, null,
                SafetyValidation + "list", SafetyValidation + "get", SafetyValidation + "devices",
                SafetyValidation + "test.create", SafetyValidation + "test.set", SafetyValidation + "test.delete",
                SafetyValidation + "group.create", SafetyValidation + "group.set", SafetyValidation + "group.delete",
                SafetyValidation + "validity", SafetyValidation + "report", SafetyValidation + "export", SafetyValidation + "import",
                SafetyValidation + "function.create", SafetyValidation + "function.set", SafetyValidation + "function.delete",
                SafetyValidation + "trace.set",
                SafetyValidation + "condition.create", SafetyValidation + "condition.set", SafetyValidation + "condition.delete",
                SafetyValidation + "master_copy.create", SafetyValidation + "master_copy.instantiate"),
            new Feature(
                "webApplicationConfiguration",
                "Default web application of a CPU web server (DefaultWebPagesFeature.WebApplicationConfigurations).",
                21, "Siemens.Engineering.HW.Features.DefaultWebPagesFeature", "WebApplicationConfigurations", null,
                "tia.hw.web_application.list", "tia.hw.web_application.default_set"),
            new Feature(
                "offlineCentralUsers",
                "Central (UMC) users and groups added offline or renamed (UmcUserComposition.CreateOfflineUmcUser).",
                20, "Siemens.Engineering.Umac.UmcUserComposition", "CreateOfflineUmcUser",
                "adding without umcUser and renaming only; the other functions for central users work in every version",
                "tia.project.umac.central.create", "tia.project.umac.central.set")
        };

        /// <summary>TIA Portal major versions whose Openness was measured for <see cref="Feature.Since"/> (V19, V20, V21).</summary>
        public static IReadOnlyList<int> MeasuredMajorVersions { get; } = new[] { 19, 20, 21 };

        /// <summary>
        /// Feature ids a measured version lacks according to <see cref="Feature.Since"/>, for a version that is not installed
        /// or could not be probed; null for a version outside <see cref="MeasuredMajorVersions"/>.
        /// </summary>
        public static IReadOnlyList<string> ReferenceMissing(int majorVersion)
        {
            return MeasuredMajorVersions.Contains(majorVersion)
                ? Features.Where(f => f.Since > majorVersion).Select(f => f.Id).ToArray()
                : null;
        }

        /// <summary>The features the given Openness lacks.</summary>
        /// <param name="resolveType">Finds an Openness type by full name, or returns null.</param>
        public static IReadOnlyList<Feature> Missing(Func<string, Type> resolveType, int majorVersion)
        {
            return Features.Where(f => !IsAvailable(f, resolveType, majorVersion)).ToList();
        }

        internal static bool IsAvailable(Feature feature, Func<string, Type> resolveType, int majorVersion)
        {
            if (feature.TypeName == null)
            {
                return majorVersion >= feature.Since;
            }

            var type = resolveType(feature.TypeName);
            if (type == null || feature.CompanionTypeNames.Any(name => resolveType(name) == null))
            {
                return false;
            }

            return feature.MemberName == null
                   || type.GetMember(feature.MemberName, BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public).Length > 0;
        }

        /// <summary>
        /// Finds Openness types of the loaded version: first in the loaded assemblies, then in the other
        /// <c>Siemens.Engineering*.dll</c> of its Openness folder (loaded on demand; only this version's folder).
        /// </summary>
        public static Func<string, Type> LoadedOpennessTypeResolver()
        {
            var installation = TiaOpennessInstallPaths.LoadedInstallation;
            var candidates = new Lazy<List<Assembly>>(() =>
            {
                var list = new List<Assembly>();
                if (installation == null || !Directory.Exists(installation.OpennessDirectory))
                {
                    return list;
                }

                foreach (var file in Directory.GetFiles(installation.OpennessDirectory, "Siemens.Engineering*.dll"))
                {
                    try
                    {
                        list.Add(Assembly.LoadFrom(file));
                    }
                    catch (Exception ex) when (ex is BadImageFormatException || ex is FileLoadException || ex is FileNotFoundException)
                    {
                        System.Diagnostics.Trace.TraceWarning("Capability probe skipped " + file + ": " + ex.Message);
                    }
                }

                return list;
            });

            return name =>
            {
                foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                {
                    if (!assembly.IsDynamic && (assembly.GetName().Name ?? string.Empty).StartsWith("Siemens.Engineering", StringComparison.Ordinal))
                    {
                        var type = assembly.GetType(name, false);
                        if (type != null)
                        {
                            return type;
                        }
                    }
                }

                return candidates.Value.Select(a => a.GetType(name, false)).FirstOrDefault(t => t != null);
            };
        }

        /// <summary>Ids of the features the Openness loaded in this process lacks (worker method <c>worker.capabilities</c>).</summary>
        public static string[] MissingInThisProcess()
        {
            var installation = TiaOpennessInstallPaths.LoadedInstallation
                ?? throw new TiaMcpException(McpErrorCodes.NotConnected, "No Openness version is loaded in this process.");
            return Missing(LoadedOpennessTypeResolver(), installation.MajorVersion).Select(f => f.Id).ToArray();
        }

        /// <summary>
        /// Capability report of one version for the client: per tool <c>full</c> or <c>partial</c>, and for partial tools the
        /// operations (or the part of them) that this version cannot do, with the version that can.
        /// </summary>
        public static object Describe(string versionLabel, IEnumerable<string> missingIds)
        {
            var missing = new HashSet<string>(missingIds ?? Enumerable.Empty<string>(), StringComparer.Ordinal);
            var missingFeatures = Features.Where(f => missing.Contains(f.Id)).ToList();
            var tools = McpToolRegistry.Tools.Select(tool =>
            {
                var unavailable = tool.Operations
                    .SelectMany(op => missingFeatures
                        .Where(f => f.Methods.Contains(op.BridgeMethod, StringComparer.Ordinal))
                        .Select(f => new
                        {
                            operation = op.Operation,
                            objectKind = op.ObjectKind,
                            scope = f.Scope ?? "whole operation",
                            needs = f.SinceLabel + " or newer",
                            feature = f.Id
                        }))
                    .ToList();
                return new
                {
                    tool = tool.Name,
                    level = unavailable.Count == 0 ? "full" : "partial",
                    operations = tool.Operations.Count(),
                    unavailable = unavailable.Count == 0 ? null : unavailable
                };
            }).ToList();

            var partial = tools.Where(t => t.level == "partial").Select(t => t.tool).ToList();
            return new
            {
                version = versionLabel,
                summary = partial.Count == 0
                    ? "Every tool and operation of this server works with " + versionLabel + "."
                    : "Every tool works with " + versionLabel + "; " + string.Join(", ", partial) + " lack the operations listed under "
                      + "unavailable (a newer TIA Portal version offers them). All other operations work.",
                tools,
                features = Features.Select(f => new
                {
                    id = f.Id,
                    available = !missing.Contains(f.Id),
                    since = f.SinceLabel,
                    description = f.Description
                }).ToArray()
            };
        }

        /// <summary>Help text of one operation about versions, or null when it works the same in every version.</summary>
        public static string DescribeAvailability(string bridgeMethod)
        {
            var parts = Features
                .Where(f => f.Methods.Contains(bridgeMethod, StringComparer.Ordinal))
                .Select(f => (f.Scope == null ? "Needs TIA Portal " : "Partly version-dependent (" + f.Scope + "): needs TIA Portal ")
                             + f.SinceLabel + " or newer.")
                .ToList();
            return parts.Count == 0 ? null : string.Join(" ", parts);
        }
    }
}
