// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Editing the safety program (Openness V21 "Runtime Groups", "Safety settings", "SafetyBaseIdProvider", "F-Signatures",
    /// "SafetyModificationsPossible"): RuntimeGroupComposition.Create/Find, RuntimeGroup.Delete and its settable members
    /// (plus the F-OB attributes), SafetySettings, SafetyBaseIdProvider.GenerateBaseId, SafetySignatureProvider on a block,
    /// and the TIA Portal GlobalSettings of the safety program. Writes need the Safety license and, with an F-password, a
    /// logon (TiaProjectSecurity(safetySessionLogin)).
    /// </summary>
    internal static partial class TiaOpennessSafetyAdministrationOperations
    {
        /// <summary>RuntimeGroup members set as CLR properties; the F-OB members go through SetAttribute.</summary>
        private static readonly string[] RuntimeGroupProperties =
        {
            "InfoDbName", "PreProcessingName", "PostProcessingName", "MaximumCycleTime", "WarnCycleTime"
        };

        private static readonly string[] RuntimeGroupAttributes = { "FOBNumber", "FOBCycleTime", "FOBPhaseShift", "FOBPriority" };

        private static readonly string[] SafetySettingsProperties =
        {
            "SafetyModeCanBeDisabled", "ActivationOfFChangeHistory", "CreateDriverInstanceDataBlocksWithoutPrefix"
        };

        private static readonly string[] SafetySettingsAttributes = { "EnableConsistentUploadFromFCpu", "EnableFCommunicationIdTag" };

        private static readonly string[] BlockNumberProperties = { "FromFB", "ToFB", "FromFC", "ToFC", "FromDB", "ToDB" };

        /// <summary>
        /// RuntimeGroupComposition.Create(name) (TIA creates the main safety FB and its instance DB), Create(name, FC) or
        /// Create(name, FB, instance DB) with existing F-blocks of the PLC.
        /// </summary>
        public static object CreateSafetyRuntimeGroup(
            Assembly asm, object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey,
            string name, string mainSafetyBlock, string mainSafetyBlockInstanceDb)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("args.name is required for tia.project.safety.runtime_group.create.");
            }

            var admin = ResolveSafetyAdministration(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, null);
            var groups = GetPublicPropertyValue(admin, "RuntimeGroups")
                ?? throw new InvalidOperationException("SafetyAdministration.RuntimeGroups is not available.");
            var arguments = new List<object> { name.Trim() };
            if (!string.IsNullOrWhiteSpace(mainSafetyBlock))
            {
                arguments.Add(TiaOpennessPlcSoftwareOperations.FindPlcBlock(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, mainSafetyBlock.Trim()));
                if (!string.IsNullOrWhiteSpace(mainSafetyBlockInstanceDb))
                {
                    arguments.Add(TiaOpennessPlcSoftwareOperations.FindPlcBlock(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, mainSafetyBlockInstanceDb.Trim()));
                }
            }

            var create = groups.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "Create" && m.GetParameters().Length == arguments.Count)
                ?? throw new InvalidOperationException("RuntimeGroupComposition.Create with " + arguments.Count + " parameters not found.");
            object group;
            try
            {
                group = create.Invoke(groups, arguments.ToArray());
            }
            catch (TargetInvocationException ex)
            {
                throw UnwrapInvocation(ex);
            }

            return new { created = true, runtimeGroup = DescribeRuntimeGroup(group) };
        }

        public static object DeleteSafetyRuntimeGroup(
            Assembly asm, object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name)
        {
            var group = FindRuntimeGroup(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name);
            InvokeVoidParameterless(group, "Delete");
            return new { deleted = true, name = name.Trim(), note = "The main safety block, its instance DB and the F-OB stay in the program." };
        }

        /// <summary>Sets RuntimeGroup members from a JSON object, e.g. {"MaximumCycleTime": 120000, "FOBCycleTime": 50000}.</summary>
        public static object SetSafetyRuntimeGroup(
            Assembly asm, object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name, string attributesJson)
        {
            var values = ParseObject(attributesJson, "attributes");
            var group = FindRuntimeGroup(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, name);
            var results = values.Select(pair => ApplyMember(group, pair.Key, pair.Value, RuntimeGroupProperties, RuntimeGroupAttributes)).ToList();
            return new { name = name.Trim(), setCount = results.Count(r => r.Status == "set"), results = results.Select(r => r.ToJson()).ToArray(), runtimeGroup = DescribeRuntimeGroup(group) };
        }

        /// <summary>SafetySettings of the F-CPU: block number ranges, safety system version and the switches.</summary>
        public static object GetSafetySettings(
            Assembly asm, object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey)
        {
            var settings = ResolveSafetySettings(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey);
            return DescribeSafetySettings(settings);
        }

        /// <summary>
        /// Sets SafetySettings from a JSON object: SafetySystemVersion (e.g. "V1.6"), SafetyModeCanBeDisabled,
        /// ActivationOfFChangeHistory, CreateDriverInstanceDataBlocksWithoutPrefix, EnableConsistentUploadFromFCpu,
        /// EnableFCommunicationIdTag, BlockNumbersManagementMode (FSystemManaged | FixedRange) and FromFB..ToDB.
        /// </summary>
        public static object SetSafetySettings(
            Assembly asm, object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string attributesJson)
        {
            var values = ParseObject(attributesJson, "attributes");
            var settings = ResolveSafetySettings(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey);
            var assignment = GetPublicPropertyValue(settings, "AssignmentOfBlockNumbers");
            var results = new List<MemberResult>();
            // FixedRange first and FSystemManaged last: block numbers can only be set while the mode is FixedRange.
            foreach (var pair in values.OrderBy(p => !string.Equals(p.Key, "BlockNumbersManagementMode", StringComparison.OrdinalIgnoreCase) ? 1
                : string.Equals(ScalarText(p.Value), "FixedRange", StringComparison.OrdinalIgnoreCase) ? 0 : 2))
            {
                if (string.Equals(pair.Key, "SafetySystemVersion", StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(SetSafetySystemVersion(settings, pair.Value));
                }
                else if (string.Equals(pair.Key, "BlockNumbersManagementMode", StringComparison.OrdinalIgnoreCase))
                {
                    results.Add(ApplyMember(assignment, "ManagementMode", pair.Value, new[] { "ManagementMode" }, new string[0], pair.Key));
                }
                else if (BlockNumberProperties.Contains(pair.Key, StringComparer.OrdinalIgnoreCase))
                {
                    results.Add(ApplyMember(assignment, pair.Key, pair.Value, BlockNumberProperties, new string[0]));
                }
                else
                {
                    results.Add(ApplyMember(settings, pair.Key, pair.Value, SafetySettingsProperties, SafetySettingsAttributes));
                }
            }

            return new
            {
                setCount = results.Count(r => r.Status == "set"),
                results = results.Select(r => r.ToJson()).ToArray(),
                settings = DescribeSafetySettings(settings)
            };
        }

        /// <summary>SafetyBaseIdProvider.GenerateBaseId of the F-CPU (S7-1500 / S7-1200 G2 F-CPUs from firmware V4.1).</summary>
        public static object GenerateSafetyBaseId(
            Assembly asm, object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey)
        {
            var admin = ResolveSafetyAdministration(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, null);
            var cpu = GetPublicPropertyValue(admin, "Parent")
                ?? throw new InvalidOperationException("SafetyAdministration.Parent (CPU) is not available.");
            var providerType = FindSafetyType(admin, "SafetyBaseIdProvider");
            var provider = TiaOpennessDeviceOperations.InvokeGetServiceAny(cpu, providerType)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "The CPU offers no SafetyBaseIdProvider (F-CPU S7-1500 / S7-1200 G2 from firmware V4.1 only).");
            InvokeVoidParameterless(provider, "GenerateBaseId");
            return new { generated = true, cpu = GetPublicPropertyValue(cpu, "Name") as string };
        }

        /// <summary>
        /// Safety printout of an F-CPU as PDF or XPS file (SafetyPrintout.Print on the CPU). TIA Portal prints through the
        /// Windows printer of the file type, so that printer must be enabled.
        /// </summary>
        public static object PrintSafety(
            Assembly asm, object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string targetPath, string content, string layout)
        {
            if (string.IsNullOrWhiteSpace(targetPath))
            {
                throw new ArgumentException("args.targetPath is required.");
            }

            var file = new System.IO.FileInfo(System.IO.Path.GetFullPath(targetPath.Trim()));
            var printerName = SafetyPrinterFor(file.Extension);
            if (file.Exists)
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists, "Target file already exists: " + file.FullName + ".", "Pass a new file as targetPath.");
            }

            var admin = ResolveSafetyAdministration(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, null);
            var cpu = GetPublicPropertyValue(admin, "Parent")
                ?? throw new InvalidOperationException("SafetyAdministration.Parent (CPU) is not available.");
            var printout = TiaOpennessDeviceOperations.InvokeGetServiceAny(cpu, FindSafetyType(admin, "SafetyPrintout"))
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "The CPU offers no SafetyPrintout (S7-1200/1500 F-CPUs only).");
            var printer = Enum.Parse(FindSafetyType(admin, "SafetyPrintoutFilePrinter"), printerName);
            var option = TiaOpennessTestSuiteOperations.ParseEnum(FindSafetyType(admin, "SafetyPrintoutOption"), content, "content", "All");
            var layoutName = string.IsNullOrWhiteSpace(layout) ? "DocuInfo_ISO_A4_Portrait" : layout.Trim();
            file.Directory?.Create();
            var printed = TiaOpennessTestSuiteOperations.Invoke(printout, "Print", printer, file, layoutName, option);
            file.Refresh();
            if ((printed is bool ok && !ok) || !file.Exists)
            {
                throw new TiaMcpException(
                    McpErrorCodes.OpennessError,
                    "TIA Portal wrote no safety printout (" + printerName + ", layout " + layoutName + ").",
                    "Compile the safety program first, check that the Windows printer is enabled (Windows features: Microsoft Print to PDF or "
                    + "Microsoft XPS Document Writer) and that the layout exists in the project or in TIA Portal.");
            }

            return new { printed = true, cpu = GetPublicPropertyValue(cpu, "Name") as string, file = file.FullName, size = file.Length, content = option.ToString(), layout = layoutName };
        }

        internal static string SafetyPrinterFor(string extension)
        {
            switch ((extension ?? string.Empty).ToLowerInvariant())
            {
                case ".pdf":
                    return "MicrosoftPrintToPdf";
                case ".xps":
                case ".oxps":
                    return "MicrosoftXpsDocumentWriter";
                default:
                    throw new ArgumentException("targetPath must end with .pdf, .xps or .oxps.");
            }
        }

        /// <summary>F-signatures of the safety program, or of one F-block (PlcBlock.GetService&lt;SafetySignatureProvider&gt;).</summary>
        public static object GetSafetySignatures(
            Assembly asm, object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string blockName)
        {
            var admin = ResolveSafetyAdministration(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, null);
            object provider;
            if (string.IsNullOrWhiteSpace(blockName))
            {
                provider = GetPublicPropertyValue(admin, "ProgramSignatures");
            }
            else
            {
                var block = TiaOpennessPlcSoftwareOperations.FindPlcBlock(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, blockName.Trim());
                provider = TiaOpennessDeviceOperations.InvokeGetServiceAny(block, FindSafetyType(admin, "SafetySignatureProvider"))
                    ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, blockName.Trim() + " has no F-signature (not an F-block).");
            }

            var signatures = new List<object>();
            if (GetPublicPropertyValue(provider, "Signatures") is IEnumerable items)
            {
                foreach (var s in items)
                {
                    var value = GetPublicPropertyValue(s, "Value");
                    signatures.Add(new
                    {
                        type = GetPublicPropertyValue(s, "Type")?.ToString(),
                        value = value is ulong u ? "0x" + u.ToString("X8", CultureInfo.InvariantCulture) : value?.ToString(),
                        missing = IsMissingSignature(value) ? (bool?)true : null
                    });
                }
            }

            return new { block = string.IsNullOrWhiteSpace(blockName) ? null : blockName.Trim(), count = signatures.Count, signatures };
        }

        /// <summary>TIA Portal GlobalSettings of the safety program (getter/setter method pairs, not properties).</summary>
        public static object GetSafetyGlobalSettings(object tiaPortalInstance)
        {
            var settings = ResolveGlobalSettings(tiaPortalInstance);
            return new
            {
                safetyModificationsPossible = InvokeGetter(settings, "SafetyModificationsPossible"),
                usernameForFChangeHistory = InvokeGetter(settings, "UsernameForFChangeHistory"),
                generationOfDefaultFailsafeProgram = InvokeGetter(settings, "GenerationOfDefaultFailsafeProgram"),
                managementOfFailsafeInSoftwareUnitsEnvironment = HasGlobalSetting(settings, SafetyUnitSetting) ? InvokeGetter(settings, SafetyUnitSetting) : null
            };
        }

        public static object SetSafetyGlobalSettings(object tiaPortalInstance, string attributesJson)
        {
            var values = ParseObject(attributesJson, "attributes");
            var settings = ResolveGlobalSettings(tiaPortalInstance);
            var allowed = new[] { "SafetyModificationsPossible", "UsernameForFChangeHistory", "GenerationOfDefaultFailsafeProgram", SafetyUnitSetting }
                .Where(a => HasGlobalSetting(settings, a)).ToArray();
            var results = new List<MemberResult>();
            foreach (var pair in values)
            {
                var member = allowed.FirstOrDefault(a => string.Equals(a, pair.Key, StringComparison.OrdinalIgnoreCase));
                if (member == null)
                {
                    results.Add(new MemberResult { Name = pair.Key, Status = "error", Message = "Not a GlobalSettings member. Allowed: " + string.Join(", ", allowed) + "." });
                    continue;
                }

                var setter = settings.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                    .First(m => m.Name == member && m.GetParameters().Length == 1);
                var before = InvokeGetter(settings, member);
                try
                {
                    setter.Invoke(settings, new[] { ConvertValue(pair.Value, setter.GetParameters()[0].ParameterType) });
                    results.Add(new MemberResult { Name = member, Status = "set", Before = before, After = InvokeGetter(settings, member) });
                }
                catch (Exception ex) when (ex is TargetInvocationException || ex is FormatException || ex is ArgumentException)
                {
                    results.Add(new MemberResult { Name = member, Status = "error", Before = before, Message = (ex is TargetInvocationException t ? UnwrapInvocation(t) : ex).Message });
                }
            }

            return new { setCount = results.Count(r => r.Status == "set"), results = results.Select(r => r.ToJson()).ToArray(), settings = GetSafetyGlobalSettings(tiaPortalInstance) };
        }

        // ------------------------------------------------------------------
        // Helpers
        // ------------------------------------------------------------------

        /// <summary>Hosts the F-program of a new F-CPU in the safety unit instead of the program blocks.</summary>
        private const string SafetyUnitSetting = "ManagementOfFailsafeInSoftwareUnitsEnvironment";

        private static bool HasGlobalSetting(object settings, string member)
        {
            return settings.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public).Any(m => m.Name == member && m.GetParameters().Length == 1);
        }

        private sealed class MemberResult
        {
            public string Name;
            public string Status;
            public object Before;
            public object After;
            public string Message;

            public object ToJson()
            {
                return new { attribute = Name, status = Status, before = Before, after = After, message = Message };
            }
        }

        private static object FindRuntimeGroup(
            Assembly asm, object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey, string name)
        {
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("args.name (F-runtime group) is required.");
            }

            var admin = ResolveSafetyAdministration(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, null);
            var groups = GetPublicPropertyValue(admin, "RuntimeGroups");
            return TryInvokeCompositionFindByName(groups, name.Trim())
                ?? throw new TiaMcpException(
                    McpErrorCodes.NotFound,
                    "F-runtime group not found: " + name.Trim() + ". Available: "
                    + string.Join(", ", EnumerateCompositionObjects(groups).Select(g => GetPublicPropertyValue(g, "Name") as string)) + ".");
        }

        private static object DescribeRuntimeGroup(object group)
        {
            var described = new Dictionary<string, object>(StringComparer.Ordinal);
            foreach (var property in new[] { "Name", "MainSafetyBlockName", "MainSafetyBlockIDbName", "FOBName", "FOBEventClass" }.Concat(RuntimeGroupProperties))
            {
                described[char.ToLowerInvariant(property[0]) + property.Substring(1)] = GetPublicPropertyValue(group, property);
            }

            foreach (var attribute in RuntimeGroupAttributes)
            {
                described[char.ToLowerInvariant(attribute[0]) + attribute.Substring(1)] = TryGetAttribute(group, attribute);
            }

            return described;
        }

        private static object ResolveSafetySettings(Assembly asm, object tiaPortalInstance, Type tiaPortalType, string projectKey, string deviceKey)
        {
            var admin = ResolveSafetyAdministration(asm, tiaPortalInstance, tiaPortalType, projectKey, deviceKey, null);
            return GetPublicPropertyValue(admin, "Settings")
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "SafetyAdministration.Settings is not available in this Openness version.");
        }

        private static object DescribeSafetySettings(object settings)
        {
            var assignment = GetPublicPropertyValue(settings, "AssignmentOfBlockNumbers");
            var described = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["safetySystemVersion"] = GetPublicPropertyValue(GetPublicPropertyValue(settings, "SafetySystemVersion"), "Value"),
                ["applicableSafetySystemVersions"] = ApplicableSafetySystemVersions(settings).Select(v => GetPublicPropertyValue(v, "Value")).ToArray(),
                ["blockNumbersManagementMode"] = GetPublicPropertyValue(assignment, "ManagementMode")?.ToString()
            };
            foreach (var property in BlockNumberProperties)
            {
                described[char.ToLowerInvariant(property[0]) + property.Substring(1)] = GetPublicPropertyValue(assignment, property);
            }

            foreach (var property in SafetySettingsProperties)
            {
                described[char.ToLowerInvariant(property[0]) + property.Substring(1)] = GetPublicPropertyValue(settings, property);
            }

            foreach (var attribute in SafetySettingsAttributes)
            {
                described[char.ToLowerInvariant(attribute[0]) + attribute.Substring(1)] = TryGetAttribute(settings, attribute);
            }

            return described;
        }

        private static IEnumerable<object> ApplicableSafetySystemVersions(object settings)
        {
            var method = settings.GetType().GetMethod("GetApplicableSafetySystemVersions", Type.EmptyTypes);
            if (method == null)
            {
                return Enumerable.Empty<object>();
            }

            try
            {
                return EnumerateCompositionObjects(method.Invoke(settings, null)).ToList();
            }
            catch (TargetInvocationException ex)
            {
                TiaMcpCallContext.AddNotice("GetApplicableSafetySystemVersions failed: " + UnwrapInvocation(ex).Message);
                return Enumerable.Empty<object>();
            }
        }

        private static MemberResult SetSafetySystemVersion(object settings, JsonNode value)
        {
            var wanted = ScalarText(value);
            var before = GetPublicPropertyValue(GetPublicPropertyValue(settings, "SafetySystemVersion"), "Value");
            var versions = ApplicableSafetySystemVersions(settings).ToList();
            var match = versions.FirstOrDefault(v => string.Equals(GetPublicPropertyValue(v, "Value") as string, wanted, StringComparison.OrdinalIgnoreCase));
            if (match == null)
            {
                return new MemberResult
                {
                    Name = "SafetySystemVersion",
                    Status = "error",
                    Before = before,
                    Message = "Not an applicable safety system version: " + wanted + ". Applicable: "
                        + string.Join(", ", versions.Select(v => GetPublicPropertyValue(v, "Value"))) + "."
                };
            }

            try
            {
                settings.GetType().GetProperty("SafetySystemVersion").SetValue(settings, match, null);
                return new MemberResult { Name = "SafetySystemVersion", Status = "set", Before = before, After = GetPublicPropertyValue(GetPublicPropertyValue(settings, "SafetySystemVersion"), "Value") };
            }
            catch (TargetInvocationException ex)
            {
                return new MemberResult { Name = "SafetySystemVersion", Status = "error", Before = before, Message = UnwrapInvocation(ex).Message };
            }
        }

        /// <summary>Writes a whitelisted CLR property or an attribute (SetAttribute) and reports before/after.</summary>
        private static MemberResult ApplyMember(object target, string name, JsonNode value, string[] properties, string[] attributes, string reportName = null)
        {
            var label = reportName ?? name;
            var property = properties.FirstOrDefault(p => string.Equals(p, name, StringComparison.OrdinalIgnoreCase));
            var attribute = attributes.FirstOrDefault(a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase));
            if (property == null && attribute == null)
            {
                return new MemberResult
                {
                    Name = label,
                    Status = "error",
                    Message = "Not writable here. Allowed: " + string.Join(", ", properties.Concat(attributes)) + "."
                };
            }

            object before = null;
            try
            {
                if (property != null)
                {
                    var info = target.GetType().GetProperty(property, BindingFlags.Instance | BindingFlags.Public)
                        ?? throw new InvalidOperationException(property + " is not available on " + target.GetType().Name + ".");
                    before = Describe(info.GetValue(target, null));
                    info.SetValue(target, ConvertValue(value, info.PropertyType), null);
                    return new MemberResult { Name = label, Status = "set", Before = before, After = Describe(info.GetValue(target, null)) };
                }

                before = TryGetAttribute(target, attribute);
                var current = before;
                var targetType = current?.GetType() ?? typeof(int);
                InvokeMember(target, "SetAttribute", new[] { attribute, ConvertValue(value, targetType) });
                return new MemberResult { Name = label, Status = "set", Before = before, After = TryGetAttribute(target, attribute) };
            }
            catch (TargetInvocationException ex)
            {
                return new MemberResult { Name = label, Status = "error", Before = before, Message = UnwrapInvocation(ex).Message };
            }
            catch (Exception ex) when (ex is FormatException || ex is ArgumentException || ex is InvalidOperationException || ex is OverflowException)
            {
                return new MemberResult { Name = label, Status = "error", Before = before, Message = ex.Message };
            }
        }

        private static object ConvertValue(JsonNode value, Type targetType)
        {
            var text = ScalarText(value);
            var underlying = Nullable.GetUnderlyingType(targetType) ?? targetType;
            if (text == null)
            {
                return underlying == typeof(string) ? null : throw new ArgumentException("A value is required for " + underlying.Name + ".");
            }

            if (underlying.IsEnum)
            {
                return Enum.Parse(underlying, text, true);
            }

            if (underlying == typeof(bool))
            {
                return bool.Parse(text);
            }

            return underlying == typeof(string) ? text : Convert.ChangeType(text, underlying, CultureInfo.InvariantCulture);
        }

        private static string ScalarText(JsonNode value)
        {
            if (value == null)
            {
                return null;
            }

            return value is JsonValue v && v.TryGetValue(out string s) ? s : value.ToJsonString().Trim('"');
        }

        private static List<KeyValuePair<string, JsonNode>> ParseObject(string json, string key)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                throw new ArgumentException("args." + key + " is required: a JSON object of name to value.");
            }

            try
            {
                var parsed = JsonNode.Parse(json) as JsonObject ?? throw new ArgumentException(key + " must be a JSON object.");
                return parsed.Select(p => new KeyValuePair<string, JsonNode>(p.Key.Trim(), p.Value)).ToList();
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new ArgumentException(key + " must be a JSON object: " + ex.Message);
            }
        }

        private static object TryGetAttribute(object target, string attribute)
        {
            try
            {
                return Describe(InvokeMember(target, "GetAttribute", new object[] { attribute }));
            }
            catch (TargetInvocationException)
            {
                // Attributes that do not apply to this CPU or group are reported as null.
                return null;
            }
        }

        private static object InvokeMember(object target, string method, object[] arguments)
        {
            var info = target.GetType().GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == method && m.GetParameters().Length == arguments.Length)
                ?? throw new InvalidOperationException(target.GetType().Name + "." + method + " not found.");
            return info.Invoke(target, arguments);
        }

        private static object Describe(object value)
        {
            return value is Enum e ? e.ToString() : value;
        }

        private static object InvokeGetter(object target, string name)
        {
            var getter = target.GetType().GetMethod(name, Type.EmptyTypes);
            if (getter == null)
            {
                return null;
            }

            try
            {
                return Describe(getter.Invoke(target, null));
            }
            catch (TargetInvocationException ex)
            {
                return "error: " + UnwrapInvocation(ex).Message;
            }
        }

        private static object ResolveGlobalSettings(object tiaPortalInstance)
        {
            var type = AppDomain.CurrentDomain.GetAssemblies()
                .Where(a => (a.GetName().Name ?? string.Empty).StartsWith("Siemens.Engineering", StringComparison.Ordinal))
                .Select(a => a.GetType("Siemens.Engineering.Safety.GlobalSettings", false))
                .FirstOrDefault(t => t != null)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "Siemens.Engineering.Safety.GlobalSettings not found (STEP 7 Safety not installed or Siemens.Engineering.Safety.dll not loaded).");
            return TiaOpennessDeviceOperations.InvokeGetServiceAny(tiaPortalInstance, type)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "TIA Portal offers no Safety GlobalSettings service.");
        }

        private static Type FindSafetyType(object context, string shortName)
        {
            var fullName = "Siemens.Engineering.Safety." + shortName;
            return context.GetType().Assembly.GetType(fullName, false)
                ?? AppDomain.CurrentDomain.GetAssemblies()
                    .Where(a => (a.GetName().Name ?? string.Empty).StartsWith("Siemens.Engineering", StringComparison.Ordinal))
                    .Select(a => a.GetType(fullName, false))
                    .FirstOrDefault(t => t != null)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, fullName + " not found.");
        }
    }
}
