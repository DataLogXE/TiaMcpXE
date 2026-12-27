// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using static TiaMcpXE.Bridge.TiaOpennessTestSuiteOperations;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Safety Validation Assistant through Openness V21 (Siemens.Engineering.SafetyValidation.dll,
    /// Project.GetService&lt;SafetyValidationAssistant&gt;): safety activation tests in groups, their safety functions with
    /// conditions and trace configuration, validity checks, Excel report, XML export and import and master copies. Openness
    /// prepares and documents the tests; it has no call that executes them on a CPU.
    /// </summary>
    public static class TiaOpennessSafetyValidationOperations
    {
        public const string MethodPrefix = "tia.project.safety_validation.";

        private const string Namespace = "Siemens.Engineering.SafetyValidation.";

        private static readonly string[] TraceAttributes = { "PretriggerTime", "RecordingDuration", "Signals" };

        public static object Dispatch(string method, StringLookupArgs args, object portal, Type portalType)
        {
            // Each case reads its own arguments so the drift tests attribute them to the right operation.
            switch (method)
            {
                case "tia.project.safety_validation.list":
                    return ListTests(Assistant(portal, portalType, args.Get("path", null)));
                case "tia.project.safety_validation.get":
                    return GetTest(Assistant(portal, portalType, args.Get("path", null)), Required(args.Get("name", null), "name"), args.Get("groupPath", null));
                case "tia.project.safety_validation.devices":
                    return ListDevices(Assistant(portal, portalType, args.Get("path", null)), args.Get("name", null), args.Get("groupPath", null));
                case "tia.project.safety_validation.test.create":
                    return CreateTest(portal, portalType, args.Get("path", null), Required(args.Get("name", null), "name"), args.Get("groupPath", null),
                        args.Get("device", null), args.Get("author", null), args.Get("copyFrom", null));
                case "tia.project.safety_validation.test.set":
                    return SetTest(portal, portalType, args.Get("path", null), Required(args.Get("name", null), "name"), args.Get("groupPath", null),
                        args.Get("newName", null), args.Get("author", null), args.Get("device", null));
                case "tia.project.safety_validation.test.delete":
                    return DeleteTest(portal, portalType, args.Get("path", null), Required(args.Get("name", null), "name"), args.Get("groupPath", null));
                case "tia.project.safety_validation.group.create":
                    return CreateGroup(portal, portalType, args.Get("path", null), Required(args.Get("groupPath", null), "groupPath"));
                case "tia.project.safety_validation.group.set":
                    return RenameGroup(portal, portalType, args.Get("path", null), Required(args.Get("groupPath", null), "groupPath"),
                        Required(args.Get("newName", null), "newName"));
                case "tia.project.safety_validation.group.delete":
                    return DeleteGroup(portal, portalType, args.Get("path", null), Required(args.Get("groupPath", null), "groupPath"));
                case "tia.project.safety_validation.validity":
                    return CheckValidity(Assistant(portal, portalType, args.Get("path", null)), Required(args.Get("name", null), "name"), args.Get("groupPath", null));
                case "tia.project.safety_validation.report":
                    return CreateReport(Assistant(portal, portalType, args.Get("path", null)), Required(args.Get("name", null), "name"), args.Get("groupPath", null),
                        Required(args.Get("targetPath", null), "targetPath"));
                case "tia.project.safety_validation.export":
                    return Export(Assistant(portal, portalType, args.Get("path", null)), Required(args.Get("name", null), "name"), args.Get("groupPath", null),
                        args.Get("safetyFunction", null), Required(args.Get("targetPath", null), "targetPath"), args.Get("exportMode", null));
                case "tia.project.safety_validation.import":
                    return Import(portal, portalType, args.Get("path", null), Required(args.Get("sourcePath", null), "sourcePath"), args.Get("name", null),
                        args.Get("groupPath", null), args.Get("importMode", null));
                case "tia.project.safety_validation.function.create":
                    return CreateFunction(portal, portalType, args.Get("path", null), Required(args.Get("name", null), "name"), args.Get("groupPath", null),
                        args.Get("testName", null), args.Get("description", null), args.Get("copyFrom", null));
                case "tia.project.safety_validation.function.set":
                    return SetFunction(portal, portalType, args.Get("path", null), Required(args.Get("name", null), "name"), args.Get("groupPath", null),
                        Required(args.Get("safetyFunction", null), "safetyFunction"), args.Get("testName", null), args.Get("description", null),
                        args.AsBool("resetResult", false));
                case "tia.project.safety_validation.function.delete":
                    return DeleteFunction(portal, portalType, args.Get("path", null), Required(args.Get("name", null), "name"), args.Get("groupPath", null),
                        Required(args.Get("safetyFunction", null), "safetyFunction"));
                case "tia.project.safety_validation.trace.set":
                    return SetTrace(portal, portalType, args.Get("path", null), Required(args.Get("name", null), "name"), args.Get("groupPath", null),
                        Required(args.Get("safetyFunction", null), "safetyFunction"),
                        args.HasArgument("enabled") ? args.AsBool("enabled", true) : (bool?)null,
                        args.AsInt("pretriggerTime"), args.AsInt("recordingDuration"),
                        args.HasArgument("signals") ? args.Get("signals", null) ?? string.Empty : null);
                case "tia.project.safety_validation.condition.create":
                    return CreateCondition(portal, portalType, args.Get("path", null), Required(args.Get("name", null), "name"), args.Get("groupPath", null),
                        Required(args.Get("safetyFunction", null), "safetyFunction"), args.Get("device", null),
                        Required(args.Get("signalUsage", null), "signalUsage"), Required(args.Get("signal", null), "signal"),
                        new ConditionValues(args.Get("initialInput", null), args.Get("executedInput", null), args.Get("response", null), args.Get("comment", null)));
                case "tia.project.safety_validation.condition.set":
                    return SetCondition(portal, portalType, args.Get("path", null), Required(args.Get("name", null), "name"), args.Get("groupPath", null),
                        Required(args.Get("safetyFunction", null), "safetyFunction"), args.AsInt("index"),
                        args.Get("device", null), args.Get("signalUsage", null), args.Get("signal", null),
                        new ConditionValues(args.Get("initialInput", null), args.Get("executedInput", null), args.Get("response", null), args.Get("comment", null)));
                case "tia.project.safety_validation.condition.delete":
                    return DeleteCondition(portal, portalType, args.Get("path", null), Required(args.Get("name", null), "name"), args.Get("groupPath", null),
                        Required(args.Get("safetyFunction", null), "safetyFunction"), args.AsInt("index"));
                case "tia.project.safety_validation.master_copy.create":
                    return CreateMasterCopy(portal, portalType, args.Get("path", null), args.Get("name", null), args.Get("groupPath", null),
                        args.Get("library", null), args.Get("targetFolder", null));
                case "tia.project.safety_validation.master_copy.instantiate":
                    return CreateFromMasterCopy(portal, portalType, args.Get("path", null), Required(args.Get("masterCopyName", null), "masterCopyName"),
                        args.Get("library", null), args.Get("sourceFolder", null), args.Get("groupPath", null));
                default:
                    throw new TiaMcpException(McpErrorCodes.MethodNotFound, "Unknown Safety Validation Assistant method: " + method + ".");
            }
        }

        // ----- read -------------------------------------------------------------------------------------------------

        private static object ListTests(object assistant)
        {
            var tests = new List<object>();
            var groups = new List<string>();
            void Walk(object testOwner, object groupComposition, string path)
            {
                tests.AddRange(Enumerate(Property(testOwner, "ActivationTests")).Select(t => DescribeTest(t, path)));
                foreach (var group in Enumerate(groupComposition))
                {
                    var childPath = path == null ? NameOf(group) : path + "/" + NameOf(group);
                    groups.Add(childPath);
                    Walk(group, Property(group, "Groups"), childPath);
                }
            }

            Walk(assistant, Property(assistant, "ActivationTestGroups"), null);
            return new { count = tests.Count, tests, groups };
        }

        private static object GetTest(object assistant, string name, string groupPath)
        {
            var test = RequireTest(assistant, name, groupPath);
            return new
            {
                test = DescribeTest(test, NullIfEmpty(NormalizePath(groupPath))),
                safetyFunctions = Enumerate(Property(test, "SafetyFunctions")).Select(DescribeFunction).ToList()
            };
        }

        private static object ListDevices(object assistant, string name, string groupPath)
        {
            var devices = string.IsNullOrWhiteSpace(name) ? EvaluationDevices(assistant) : TestDevices(RequireTest(assistant, name, groupPath));
            return new
            {
                usableFor = string.IsNullOrWhiteSpace(name) ? "evaluation device of a test" : "conditions of test " + name.Trim(),
                count = devices.Count,
                devices = devices.Select(d => new { name = NameOf(d), station = StationName(d) }).ToList()
            };
        }

        private static object DescribeTest(object test, string groupPath)
        {
            return new
            {
                name = NameOf(test),
                groupPath,
                author = TryProperty(test, "Author") as string,
                evaluationDevice = TryProperty(test, "EvaluationDeviceName") as string,
                overallState = TryProperty(test, "OverallState")?.ToString(),
                safetyFunctionCount = Enumerate(TryProperty(test, "SafetyFunctions")).Count()
            };
        }

        private static object DescribeFunction(object function)
        {
            return new
            {
                name = NameOf(function),
                testName = TryProperty(function, "TestName") as string,
                description = TryProperty(function, "Description") as string,
                testState = TryProperty(function, "TestState")?.ToString(),
                conditions = Enumerate(TryProperty(function, "Conditions")).Select(DescribeCondition).ToList(),
                trace = DescribeTrace(TryProperty(function, "TraceConfiguration"))
            };
        }

        private static object DescribeCondition(object condition, int index)
        {
            return new
            {
                index,
                device = TryProperty(condition, "DeviceName") as string,
                signalUsage = TryProperty(condition, "SignalUsage")?.ToString(),
                signal = TryProperty(condition, "SignalName") as string,
                initialInput = ValueForJson(TryProperty(condition, "InitialInput")),
                executedInput = ValueForJson(TryProperty(condition, "ExecutedInput")),
                response = ValueForJson(TryProperty(condition, "Response")),
                comment = NullIfEmpty(TryProperty(condition, "Comment") as string)
            };
        }

        private static object DescribeTrace(object trace)
        {
            if (trace == null)
            {
                return null;
            }

            var values = TraceAttributes.ToDictionary(n => n, n => TryAttribute(trace, n));
            return new
            {
                enabled = TryProperty(trace, "IsTraced") as bool?,
                pretriggerTime = values["PretriggerTime"],
                recordingDuration = values["RecordingDuration"],
                signals = Enumerate(values["Signals"]).Select(s => s.ToString()).ToList()
            };
        }

        private static object ValueForJson(object value)
        {
            return value is Enum ? value.ToString() : value;
        }

        // ----- tests and groups -------------------------------------------------------------------------------------

        private static object CreateTest(
            object portal, Type portalType, string projectKey, string name, string groupPath, string device, string author, string copyFrom)
        {
            if (string.IsNullOrWhiteSpace(device) == string.IsNullOrWhiteSpace(copyFrom))
            {
                throw new ArgumentException("Pass either device (evaluation device of a new test) or copyFrom (path of the test to duplicate).");
            }

            var assistant = Assistant(portal, portalType, projectKey);
            var checkedName = CheckName(name);
            var tests = Property(RequireTestOwner(assistant, groupPath), "ActivationTests");
            RefuseExisting(tests, "Activation test", checkedName);
            object source = null;
            object evaluationDevice = null;
            if (string.IsNullOrWhiteSpace(copyFrom))
            {
                evaluationDevice = RequireDevice(EvaluationDevices(assistant), device, null);
            }
            else
            {
                SplitPath(copyFrom, out var sourceGroup, out var sourceName);
                source = RequireTest(assistant, sourceName, sourceGroup);
            }

            return Write(portal, portalType, projectKey, "Create activation test", () =>
            {
                var test = source == null ? Invoke(tests, "Create", checkedName, evaluationDevice) : Invoke(tests, "CreateFrom", source);
                if (source != null)
                {
                    SetProperty(test, "Name", checkedName);
                }

                if (!string.IsNullOrWhiteSpace(author))
                {
                    SetProperty(test, "Author", author.Trim());
                }

                return new { created = true, test = DescribeTest(test, NullIfEmpty(NormalizePath(groupPath))) };
            });
        }

        private static object SetTest(
            object portal, Type portalType, string projectKey, string name, string groupPath, string newName, string author, string device)
        {
            if (string.IsNullOrWhiteSpace(newName) && string.IsNullOrWhiteSpace(author) && string.IsNullOrWhiteSpace(device))
            {
                throw new ArgumentException("Provide newName, author and/or device.");
            }

            var assistant = Assistant(portal, portalType, projectKey);
            var test = RequireTest(assistant, name, groupPath);
            var checkedName = string.IsNullOrWhiteSpace(newName) ? null : CheckName(newName);
            if (checkedName != null && !string.Equals(checkedName, NameOf(test), StringComparison.OrdinalIgnoreCase))
            {
                RefuseExisting(Property(RequireTestOwner(assistant, groupPath), "ActivationTests"), "Activation test", checkedName);
            }

            var evaluationDevice = string.IsNullOrWhiteSpace(device) ? null : RequireDevice(EvaluationDevices(assistant), device, null);
            return Write(portal, portalType, projectKey, "Set activation test", () =>
            {
                if (evaluationDevice != null)
                {
                    Invoke(test, "ChangeEvaluationDevice", evaluationDevice);
                }

                if (!string.IsNullOrWhiteSpace(author))
                {
                    SetProperty(test, "Author", author.Trim());
                }

                if (checkedName != null)
                {
                    SetProperty(test, "Name", checkedName);
                }

                return new { updated = true, test = DescribeTest(test, NullIfEmpty(NormalizePath(groupPath))) };
            });
        }

        private static object DeleteTest(object portal, Type portalType, string projectKey, string name, string groupPath)
        {
            var test = RequireTest(Assistant(portal, portalType, projectKey), name, groupPath);
            return Write(portal, portalType, projectKey, "Delete activation test", () =>
            {
                var deleted = DescribeTest(test, NullIfEmpty(NormalizePath(groupPath)));
                Invoke(test, "Delete");
                return new { deleted = true, test = deleted };
            });
        }

        private static object CreateGroup(object portal, Type portalType, string projectKey, string groupPath)
        {
            var assistant = Assistant(portal, portalType, projectKey);
            var segments = NormalizePath(groupPath).Split('/').Select(CheckName).ToList();
            return Write(portal, portalType, projectKey, "Create activation test group", () =>
            {
                var groups = Property(assistant, "ActivationTestGroups");
                var created = new List<string>();
                var path = string.Empty;
                foreach (var segment in segments)
                {
                    path = path.Length == 0 ? segment : path + "/" + segment;
                    var group = FindByName(groups, segment);
                    if (group == null)
                    {
                        group = Invoke(groups, "Create", segment);
                        created.Add(path);
                    }

                    groups = Property(group, "Groups");
                }

                return new { created = created.Count > 0, groupPath = path, createdGroups = created };
            });
        }

        private static object RenameGroup(object portal, Type portalType, string projectKey, string groupPath, string newName)
        {
            var group = RequireTestOwner(Assistant(portal, portalType, projectKey), groupPath);
            var checkedName = CheckName(newName);
            return Write(portal, portalType, projectKey, "Rename activation test group", () =>
            {
                var before = NameOf(group);
                SetProperty(group, "Name", checkedName);
                return new { renamed = true, before, name = NameOf(group) };
            });
        }

        private static object DeleteGroup(object portal, Type portalType, string projectKey, string groupPath)
        {
            var group = RequireTestOwner(Assistant(portal, portalType, projectKey), groupPath);
            return Write(portal, portalType, projectKey, "Delete activation test group", () =>
            {
                var tests = CountTests(group);
                Invoke(group, "Delete");
                return new { deleted = true, groupPath = NormalizePath(groupPath), deletedTests = tests };
            });
        }

        private static int CountTests(object group)
        {
            return Enumerate(Property(group, "ActivationTests")).Count() + Enumerate(Property(group, "Groups")).Sum(CountTests);
        }

        // ----- validity, report, files ------------------------------------------------------------------------------

        private static object CheckValidity(object assistant, string name, string groupPath)
        {
            var test = RequireTest(assistant, name, groupPath);
            var overall = Validity(test);
            var functions = Enumerate(Property(test, "SafetyFunctions")).Select(f => new
            {
                name = NameOf(f),
                validity = Validity(f),
                conditions = Enumerate(Property(f, "Conditions")).Select((c, index) => new { index, signal = TryProperty(c, "SignalName") as string, validity = Validity(c) }).ToList(),
                trace = Validity(Property(f, "TraceConfiguration"))
            }).ToList();
            return new { valid = overall.State == "Okay", test = NameOf(test), validity = overall, safetyFunctions = functions };
        }

        private sealed class ValidityResult
        {
            public string State { get; set; }

            public long ErrorCount { get; set; }

            public List<string> Messages { get; set; }
        }

        private static ValidityResult Validity(object item)
        {
            var result = Invoke(RequireService(item, "TestValidity"), "CheckValidity");
            return new ValidityResult
            {
                State = Property(result, "State").ToString(),
                ErrorCount = Convert.ToInt64(Property(result, "ErrorCount"), CultureInfo.InvariantCulture),
                Messages = Enumerate(Property(result, "Messages")).Select(m => m.ToString()).ToList()
            };
        }

        private static object CreateReport(object assistant, string name, string groupPath, string targetPath)
        {
            var test = RequireTest(assistant, name, groupPath);
            var file = NewFile(targetPath, ".xlsx");
            Invoke(RequireService(test, "ActivationTestPrintout"), "Generate", file);
            return WrittenFile(file, "report");
        }

        private static object Export(object assistant, string name, string groupPath, string safetyFunction, string targetPath, string exportMode)
        {
            var test = RequireTest(assistant, name, groupPath);
            var item = string.IsNullOrWhiteSpace(safetyFunction) ? test : RequireFunction(test, safetyFunction);
            var file = NewFile(targetPath, ".xml");
            Invoke(item, "Export", file, ParseEnum(RequireType("Siemens.Engineering.ExportOptions"), exportMode, "exportMode", "None"));
            return WrittenFile(file, "export");
        }

        private static object Import(
            object portal, Type portalType, string projectKey, string sourcePath, string name, string groupPath, string importMode)
        {
            var file = new FileInfo(Path.GetFullPath(sourcePath.Trim()));
            if (!file.Exists)
            {
                throw new TiaMcpException(McpErrorCodes.NotFound, "Import file not found: " + file.FullName + ".");
            }

            var assistant = Assistant(portal, portalType, projectKey);
            var functions = !string.IsNullOrWhiteSpace(name);
            var target = functions
                ? Property(RequireTest(assistant, name, groupPath), "SafetyFunctions")
                : Property(RequireTestOwner(assistant, groupPath), "ActivationTests");
            var options = ParseEnum(
                RequireType(functions ? "Siemens.Engineering.ImportOptions" : Namespace + "ActivationTestImportOptions"), importMode, "importMode", "None");
            return Write(portal, portalType, projectKey, "Import activation tests", () =>
            {
                var imported = Enumerate(Invoke(target, "Import", file, options)).ToList();
                if (imported.Count == 0)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.ImportFailed,
                        "TIA Portal imported nothing from " + file.FullName + ".",
                        "A file of a safety function needs name (the activation test that takes it); a file of an activation test is imported without name.");
                }

                return new
                {
                    imported = imported.Count,
                    tests = functions ? null : imported.Select(t => DescribeTest(t, NullIfEmpty(NormalizePath(groupPath)))).ToList(),
                    safetyFunctions = functions ? imported.Select(DescribeFunction).ToList() : null
                };
            });
        }

        // ----- safety functions -------------------------------------------------------------------------------------

        private static object CreateFunction(
            object portal, Type portalType, string projectKey, string name, string groupPath, string testName, string description, string copyFrom)
        {
            var test = RequireTest(Assistant(portal, portalType, projectKey), name, groupPath);
            var source = string.IsNullOrWhiteSpace(copyFrom) ? null : RequireFunction(test, copyFrom);
            return Write(portal, portalType, projectKey, "Create safety function", () =>
            {
                var functions = Property(test, "SafetyFunctions");
                var function = source == null ? Invoke(functions, "Create") : Invoke(functions, "CreateFrom", source);
                SetTexts(function, testName, description);
                return new { created = true, test = NameOf(test), safetyFunction = DescribeFunction(function) };
            });
        }

        private static object SetFunction(
            object portal, Type portalType, string projectKey, string name, string groupPath, string safetyFunction, string testName, string description,
            bool resetResult)
        {
            if (testName == null && description == null && !resetResult)
            {
                throw new ArgumentException("Provide testName, description and/or resetResult true.");
            }

            var function = RequireFunction(RequireTest(Assistant(portal, portalType, projectKey), name, groupPath), safetyFunction);
            return Write(portal, portalType, projectKey, "Set safety function", () =>
            {
                if (resetResult)
                {
                    Invoke(function, "ResetTestResult");
                }

                SetTexts(function, testName, description);
                return new { updated = true, safetyFunction = DescribeFunction(function) };
            });
        }

        private static void SetTexts(object function, string testName, string description)
        {
            if (testName != null)
            {
                SetProperty(function, "TestName", testName);
            }

            if (description != null)
            {
                SetProperty(function, "Description", description);
            }
        }

        private static object DeleteFunction(object portal, Type portalType, string projectKey, string name, string groupPath, string safetyFunction)
        {
            var function = RequireFunction(RequireTest(Assistant(portal, portalType, projectKey), name, groupPath), safetyFunction);
            return Write(portal, portalType, projectKey, "Delete safety function", () =>
            {
                var deleted = DescribeFunction(function);
                Invoke(function, "Delete");
                return new { deleted = true, safetyFunction = deleted };
            });
        }

        private static object SetTrace(
            object portal, Type portalType, string projectKey, string name, string groupPath, string safetyFunction, bool? enabled, int? pretriggerTime,
            int? recordingDuration, string signals)
        {
            if (enabled == null && pretriggerTime == null && recordingDuration == null && signals == null)
            {
                throw new ArgumentException("Provide enabled, pretriggerTime, recordingDuration and/or signals.");
            }

            var function = RequireFunction(RequireTest(Assistant(portal, portalType, projectKey), name, groupPath), safetyFunction);
            return Write(portal, portalType, projectKey, "Set trace configuration", () =>
            {
                var trace = Property(function, "TraceConfiguration");

                // The other values exist only while the trace is on, so it is switched on first.
                if (enabled.HasValue)
                {
                    SetProperty(trace, "IsTraced", enabled.Value);
                }

                if (pretriggerTime.HasValue)
                {
                    Invoke(trace, "SetAttribute", "PretriggerTime", pretriggerTime.Value);
                }

                if (recordingDuration.HasValue)
                {
                    Invoke(trace, "SetAttribute", "RecordingDuration", recordingDuration.Value);
                }

                if (signals != null)
                {
                    Invoke(trace, "SetAttribute", "Signals", PlcObjectSelection.ParseList(signals).ToList());
                }

                return new { updated = true, safetyFunction = NameOf(function), trace = DescribeTrace(trace) };
            });
        }

        // ----- conditions -------------------------------------------------------------------------------------------

        /// <summary>The writable values of a condition; null leaves a value as it is.</summary>
        private sealed class ConditionValues
        {
            public ConditionValues(string initialInput, string executedInput, string response, string comment)
            {
                Inputs = new[]
                {
                    new KeyValuePair<string, string>("InitialInput", initialInput),
                    new KeyValuePair<string, string>("ExecutedInput", executedInput),
                    new KeyValuePair<string, string>("Response", response)
                }.Where(v => !string.IsNullOrWhiteSpace(v.Value)).ToList();
                Comment = comment;
            }

            public IReadOnlyList<KeyValuePair<string, string>> Inputs { get; }

            public string Comment { get; }

            public bool IsEmpty => Inputs.Count == 0 && Comment == null;

            public void Apply(object condition)
            {
                foreach (var input in Inputs)
                {
                    SetProperty(condition, input.Key, ParseConditionValue(input.Value));
                }

                if (Comment != null)
                {
                    SetProperty(condition, "Comment", Comment);
                }
            }
        }

        /// <summary>
        /// A condition value: true or false for a Bool signal, a number for the others, or a name of the enum ConditionValue
        /// (NotRelevant).
        /// </summary>
        internal static object ParseConditionValue(string text)
        {
            var value = text.Trim();
            if (bool.TryParse(value, out var flag))
            {
                return flag;
            }

            if (int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number))
            {
                return number;
            }

            if (double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out var real))
            {
                return real;
            }

            return string.Equals(value, "NotRelevant", StringComparison.OrdinalIgnoreCase)
                ? Enum.Parse(RequireType(Namespace + "ConditionValue"), "NotRelevant")
                : throw new ArgumentException("A condition value must be true, false, NotRelevant or a number, got '" + value + "'.");
        }

        private static object CreateCondition(
            object portal, Type portalType, string projectKey, string name, string groupPath, string safetyFunction, string device, string signalUsage,
            string signal, ConditionValues values)
        {
            var test = RequireTest(Assistant(portal, portalType, projectKey), name, groupPath);
            var function = RequireFunction(test, safetyFunction);
            var usage = ParseEnum(RequireType(Namespace + "SignalUsage"), signalUsage, "signalUsage", string.Empty);
            var item = RequireDevice(TestDevices(test), device, TryProperty(test, "EvaluationDeviceName") as string);
            return Write(portal, portalType, projectKey, "Create condition", () =>
            {
                var conditions = Property(function, "Conditions");
                var condition = Invoke(conditions, "Create", item, usage, signal.Trim());
                values.Apply(condition);
                return new { created = true, safetyFunction = NameOf(function), condition = DescribeCondition(condition, Enumerate(conditions).Count() - 1) };
            });
        }

        private static object SetCondition(
            object portal, Type portalType, string projectKey, string name, string groupPath, string safetyFunction, int? index, string device,
            string signalUsage, string signal, ConditionValues values)
        {
            if (values.IsEmpty && string.IsNullOrWhiteSpace(device) && string.IsNullOrWhiteSpace(signalUsage) && string.IsNullOrWhiteSpace(signal))
            {
                throw new ArgumentException("Provide device, signalUsage, signal, initialInput, executedInput, response and/or comment.");
            }

            var test = RequireTest(Assistant(portal, portalType, projectKey), name, groupPath);
            var condition = RequireCondition(RequireFunction(test, safetyFunction), index, out var position);
            var deviceName = string.IsNullOrWhiteSpace(device) ? null : NameOf(RequireDevice(TestDevices(test), device, null));
            var usage = string.IsNullOrWhiteSpace(signalUsage) ? null : ParseEnum(RequireType(Namespace + "SignalUsage"), signalUsage, "signalUsage", string.Empty);
            return Write(portal, portalType, projectKey, "Set condition", () =>
            {
                if (deviceName != null)
                {
                    SetProperty(condition, "DeviceName", deviceName);
                }

                if (usage != null)
                {
                    SetProperty(condition, "SignalUsage", usage);
                }

                if (!string.IsNullOrWhiteSpace(signal))
                {
                    SetProperty(condition, "SignalName", signal.Trim());
                }

                values.Apply(condition);
                return new { updated = true, condition = DescribeCondition(condition, position) };
            });
        }

        private static object DeleteCondition(
            object portal, Type portalType, string projectKey, string name, string groupPath, string safetyFunction, int? index)
        {
            var condition = RequireCondition(RequireFunction(RequireTest(Assistant(portal, portalType, projectKey), name, groupPath), safetyFunction), index, out var position);
            return Write(portal, portalType, projectKey, "Delete condition", () =>
            {
                var deleted = DescribeCondition(condition, position);
                Invoke(condition, "Delete");
                return new { deleted = true, condition = deleted };
            });
        }

        // ----- master copies ----------------------------------------------------------------------------------------

        private static object CreateMasterCopy(
            object portal, Type portalType, string projectKey, string name, string groupPath, string library, string targetFolder)
        {
            if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(groupPath))
            {
                throw new ArgumentException("Pass name (activation test) or groupPath (group of activation tests).");
            }

            var assistant = Assistant(portal, portalType, projectKey);
            var item = string.IsNullOrWhiteSpace(name) ? RequireTestOwner(assistant, groupPath) : RequireTest(assistant, name, groupPath);
            var root = MasterCopyRoot(portal, portalType, projectKey, library);
            var createdFolders = new List<string>();
            var folder = TiaOpennessProjectLibraryOperations.ResolveLibraryFolder(root, targetFolder, create: true, createdFolders: createdFolders);
            var copy = Invoke(Property(folder, "MasterCopies"), "Create", item);
            return new
            {
                created = true,
                masterCopyName = NameOf(copy),
                targetFolder = NullIfEmpty(NormalizePath(targetFolder)),
                createdFolders = createdFolders.Count == 0 ? null : createdFolders
            };
        }

        private static object CreateFromMasterCopy(
            object portal, Type portalType, string projectKey, string masterCopyName, string library, string sourceFolder, string groupPath)
        {
            var assistant = Assistant(portal, portalType, projectKey);
            var root = MasterCopyRoot(portal, portalType, projectKey, library);
            var folder = TiaOpennessProjectLibraryOperations.ResolveLibraryFolder(root, sourceFolder, create: false)
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Master copy folder not found: " + sourceFolder + ".", ListMasterCopiesHint);
            var copy = FindByName(Property(folder, "MasterCopies"), masterCopyName)
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Master copy '" + masterCopyName.Trim() + "' not found.", ListMasterCopiesHint);
            var owner = RequireTestOwner(assistant, groupPath);
            var path = NullIfEmpty(NormalizePath(groupPath));

            object CreateTest() => Write(portal, portalType, projectKey, "Create test from master copy", () =>
                new { created = true, groupPath = path, test = DescribeTest(Invoke(Property(owner, "ActivationTests"), "CreateFrom", copy), path) });

            object CreateGroup() => Write(portal, portalType, projectKey, "Create group from master copy", () =>
            {
                var group = Invoke(path == null ? Property(assistant, "ActivationTestGroups") : Property(owner, "Groups"), "CreateFrom", copy);
                return new { created = true, groupPath = path == null ? NameOf(group) : path + "/" + NameOf(group), test = (object)null };
            });

            // TIA Portal V21 leaves ContentDescriptions of these master copies empty, so the content (test or group) is not known
            // beforehand: try the test first, then the group.
            try
            {
                return CreateTest();
            }
            catch (Exception testError) when (!(testError is OutOfMemoryException))
            {
                try
                {
                    return CreateGroup();
                }
                catch (Exception groupError) when (!(groupError is OutOfMemoryException))
                {
                    throw new TiaMcpException(McpErrorCodes.OpennessError, "Master copy '" + masterCopyName.Trim() + "' can be created neither as "
                        + "activation test (" + testError.GetBaseException().Message.Trim() + ") nor as group (" + groupError.GetBaseException().Message.Trim() + ").",
                        "Use a master copy stored with TiaSafetyValidation(masterCopyCreate).");
                }
            }
        }

        // ----- resolve ----------------------------------------------------------------------------------------------

        private static object Assistant(object portal, Type portalType, string projectKey)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            var type = FindType(Namespace + "SafetyValidationAssistant")
                ?? throw new TiaMcpException(McpErrorCodes.NotSupportedInVersion, "This TIA Portal version has no Openness API of the Safety Validation Assistant.",
                    "TiaSafetyValidation needs TIA Portal V21 or newer.");
            return TiaOpennessDeviceOperations.InvokeGetServiceAny(project, type)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, "The project offers no SafetyValidationAssistant.",
                    "STEP 7 Safety must be installed for this TIA Portal version.");
        }

        private static object RequireService(object owner, string typeName)
        {
            return TiaOpennessDeviceOperations.InvokeGetServiceAny(owner, RequireType(Namespace + typeName))
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, owner.GetType().Name + " offers no " + typeName + ".");
        }

        /// <summary>The assistant for an empty path, else the user group; both have ActivationTests.</summary>
        private static object RequireTestOwner(object assistant, string groupPath)
        {
            var path = NormalizePath(groupPath);
            if (path.Length == 0)
            {
                return assistant;
            }

            object owner = null;
            var groups = Property(assistant, "ActivationTestGroups");
            foreach (var segment in path.Split('/'))
            {
                owner = FindByName(groups, segment)
                    ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Activation test group not found: " + path + ".", "TiaSafetyValidation(list) lists the groups.");
                groups = Property(owner, "Groups");
            }

            return owner;
        }

        private static object RequireTest(object assistant, string name, string groupPath)
        {
            var tests = Property(RequireTestOwner(assistant, groupPath), "ActivationTests");
            return FindByName(tests, name) ?? throw NotFound("Activation test", name, tests, "TiaSafetyValidation(list) lists the tests with their groupPath.");
        }

        private static object RequireFunction(object test, string name)
        {
            var functions = Property(test, "SafetyFunctions");
            return FindByName(functions, name)
                ?? Enumerate(functions).FirstOrDefault(f => string.Equals(TryProperty(f, "TestName") as string, name.Trim(), StringComparison.OrdinalIgnoreCase))
                ?? throw NotFound("Safety function", name, functions, "TiaSafetyValidation(get) lists the safety functions of a test.");
        }

        private static object RequireCondition(object function, int? index, out int position)
        {
            var conditions = Enumerate(Property(function, "Conditions")).ToList();
            position = index ?? throw new ArgumentException("args.index is required (integer as string, from TiaSafetyValidation(get)).");
            return position >= 0 && position < conditions.Count
                ? conditions[position]
                : throw new TiaMcpException(McpErrorCodes.NotFound,
                    "Condition " + position + " not found; the safety function has " + conditions.Count + " condition(s).", "TiaSafetyValidation(get) lists them.");
        }

        private static IReadOnlyList<object> EvaluationDevices(object assistant)
        {
            return Enumerate(Invoke(RequireService(assistant, "DeviceQuery"), "EvaluationDevices")).ToList();
        }

        private static IReadOnlyList<object> TestDevices(object test)
        {
            return Enumerate(Invoke(test, "AvailableDevices")).ToList();
        }

        private static object RequireDevice(IReadOnlyList<object> devices, string name, string defaultName)
        {
            var wanted = string.IsNullOrWhiteSpace(name) ? defaultName : name.Trim();
            var matches = devices.Where(d => string.Equals(NameOf(d), wanted, StringComparison.OrdinalIgnoreCase)).ToList();
            if (matches.Count == 0)
            {
                matches = devices.Where(d => string.Equals(StationName(d), wanted, StringComparison.OrdinalIgnoreCase)).ToList();
            }

            return matches.Count == 1
                ? matches[0]
                : throw new TiaMcpException(
                    matches.Count == 0 ? McpErrorCodes.NotFound : McpErrorCodes.InvalidArgument,
                    (matches.Count == 0 ? "Device not usable here: " : "Several devices match: ") + (wanted ?? "(none)") + ". Available: "
                    + (devices.Count == 0 ? "(none)" : string.Join(", ", devices.Select(NameOf))) + ".",
                    "TiaSafetyValidation(devicesList) lists the evaluation devices, with name the devices for the conditions of a test.");
        }

        private static string StationName(object item)
        {
            while (item != null && TiaOpennessDeviceOperations.PublicTypeName(item) != "Device")
            {
                item = TryProperty(item, "Parent");
            }

            return item == null ? null : NameOf(item);
        }

        private static object FindByName(object composition, string name)
        {
            return Enumerate(composition).FirstOrDefault(i => string.Equals(NameOf(i), name.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        private static void RefuseExisting(object composition, string label, string name)
        {
            if (FindByName(composition, name) != null)
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists, label + " '" + name + "' already exists.");
            }
        }

        private static TiaMcpException NotFound(string label, string name, object composition, string hint)
        {
            var available = Enumerate(composition).Select(NameOf).Take(30).ToList();
            return new TiaMcpException(McpErrorCodes.NotFound,
                label + " not found: " + name.Trim() + ". Available: " + (available.Count == 0 ? "(none)" : string.Join(", ", available)) + ".", hint);
        }

        /// <summary>Splits "Group/Sub/Test" into the group path and the test name.</summary>
        internal static void SplitPath(string path, out string groupPath, out string name)
        {
            var normalized = NormalizePath(path);
            var separator = normalized.LastIndexOf('/');
            groupPath = separator < 0 ? null : normalized.Substring(0, separator);
            name = normalized.Substring(separator + 1);
        }

        // ----- files and writes -------------------------------------------------------------------------------------

        private static FileInfo NewFile(string targetPath, string extension)
        {
            var file = new FileInfo(Path.GetFullPath(targetPath.Trim()));
            if (!string.Equals(file.Extension, extension, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("targetPath must end with " + extension + ".");
            }

            if (file.Exists)
            {
                throw new TiaMcpException(McpErrorCodes.AlreadyExists, "Target file already exists: " + file.FullName + ".", "Pass a new file as targetPath.");
            }

            file.Directory?.Create();
            return file;
        }

        private static object WrittenFile(FileInfo file, string kind)
        {
            file.Refresh();
            return file.Exists
                ? new { file = file.FullName, size = file.Length }
                : throw new TiaMcpException(McpErrorCodes.OpennessError, "TIA Portal wrote no " + kind + " file: " + file.FullName + ".");
        }

        private static object TryAttribute(object target, string name)
        {
            try
            {
                return Invoke(target, "GetAttribute", name);
            }
            catch (Exception ex) when (!TiaOpennessExceptionClassifier.IsSessionLoss(ex))
            {
                // Openness offers the trace values only while the trace is on.
                return null;
            }
        }

        private static object Write(object portal, Type portalType, string projectKey, string description, Func<object> work)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(portal, portalType, projectKey, out _);
            return TiaOpennessDeviceOperations.RunWithOpennessProjectWriteTransactionIfAny(portal, project, description, work);
        }
    }
}
