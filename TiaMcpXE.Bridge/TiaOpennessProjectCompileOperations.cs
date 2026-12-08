// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Project compilation via TIA Openness (system manual ch. 5.3.13). Iterates the project's devices
    /// and invokes <c>ICompilable.Compile</c> obtained from <c>IEngineeringServiceProvider.GetService</c>.
    /// </summary>
    internal static partial class TiaOpennessProjectOperations
    {
        private const string ICompilableName1 = "Siemens.Engineering.Compiler.ICompilable";
        private const string ICompilableName2 = "Siemens.Engineering.ICompilable";

        public static object CompileProject(Assembly engineeringAssembly, object tiaPortalInstance, Type tiaPortalType, string projectPathOrName)
        {
            var compilableType = ResolveCompilableType(engineeringAssembly);
            var prj = ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectPathOrName, out _);
            var devices = TiaOpennessDeviceOperations.EnumerateAllProjectDevices(prj).Select(d => d.Device).ToList();
            if (devices.Count == 0)
            {
                return new
                {
                    state = "NoDevices",
                    errorCount = 0,
                    warningCount = 0,
                    items = new List<object>(),
                    summary = "No devices; nothing compiled."
                };
            }

            var items = new List<object>();
            var allMessages = new List<object>();
            var totalErrors = 0;
            var totalWarnings = 0;
            var index = 0;
            var firstDeviceByMessage = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var dev in devices)
            {
                TiaMcpCallContext.ReportProgress(index++, devices.Count, GetStringProperty(dev, "Name"));
                if (dev == null)
                {
                    continue;
                }

                var deviceName = GetStringProperty(dev, "Name");
                var svc = GetCompilableService(dev, compilableType);
                if (svc == null)
                {
                    items.Add(new
                    {
                        device = deviceName ?? "?",
                        state = "Skipped",
                        errorCount = 0,
                        warningCount = 0,
                        summary = "Skip (no ICompilable on device)"
                    });
                    continue;
                }

                var result = CompileViaICompilable(svc);

                // A CPU and its IO devices compile the same hardware, so TIA reports the CPU messages again under each IO
                // device (live test: errorCount 6 for 4 errors). Report each message once, at the
                // first device that had it, and count it once.
                var own = new List<object>();
                var repeatedErrors = 0;
                var repeatedWarnings = 0;
                string repeatedFrom = null;
                foreach (var message in result.Messages ?? new List<object>())
                {
                    var path = MessageField(message, "path");
                    if (string.IsNullOrEmpty(path))
                    {
                        continue;
                    }

                    var key = path + "" + MessageField(message, "description");
                    if (firstDeviceByMessage.TryGetValue(key, out var firstDevice))
                    {
                        repeatedFrom = repeatedFrom ?? firstDevice;
                        var messageState = MessageField(message, "state");
                        if (string.Equals(messageState, "Error", StringComparison.OrdinalIgnoreCase))
                        {
                            repeatedErrors++;
                        }
                        else if (string.Equals(messageState, "Warning", StringComparison.OrdinalIgnoreCase))
                        {
                            repeatedWarnings++;
                        }

                        continue;
                    }

                    firstDeviceByMessage[key] = deviceName ?? "?";
                    own.Add(message);
                }

                var ownErrors = Math.Max(0, result.ErrorCount - repeatedErrors);
                var ownWarnings = Math.Max(0, result.WarningCount - repeatedWarnings);
                totalErrors += ownErrors;
                totalWarnings += ownWarnings;
                var repeated = repeatedErrors + repeatedWarnings;
                items.Add(new
                {
                    device = deviceName ?? "?",
                    state = result.State,
                    errorCount = ownErrors,
                    warningCount = ownWarnings,
                    summary = result.Summary,
                    messages = own,
                    repeatedMessages = repeated > 0
                        ? (object)new { count = repeated, sameAs = repeatedFrom, note = "Also reported by TIA for this device; listed and counted only under " + repeatedFrom + "." }
                        : null
                });
                allMessages.AddRange(own);
            }

            // Devices that share hardware (CPU and its IO devices) report the same message; diagnose each one once.
            var allDiagnoses = TiaCompileDiagnostics.Diagnose(allMessages.GroupBy(m => m.ToString()).Select(g => g.First()));

            return new
            {
                state = "Completed",
                errorCount = totalErrors,
                warningCount = totalWarnings,
                items,
                diagnoses = allDiagnoses.Count == 0 ? null : allDiagnoses,
                hint = TiaCompileDiagnostics.Hint(totalErrors, allDiagnoses),
                summary = "Compile project (devices, ICompilable)"
            };
        }

        private static string MessageField(object message, string name)
        {
            return message?.GetType().GetProperty(name)?.GetValue(message, null)?.ToString();
        }

        /// <summary>Openness ICompilable service type (Siemens.Engineering.Compiler.ICompilable).</summary>
        internal static Type ResolveCompilableType(Assembly engineeringAssembly)
        {
            return engineeringAssembly.GetType(ICompilableName1)
                ?? engineeringAssembly.GetType(ICompilableName2)
                ?? throw new InvalidOperationException("ICompilable type not found in Openness assembly.");
        }

        internal static object GetCompilableService(object serviceProvider, Type iCompilable)
        {
            foreach (var m in serviceProvider.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .Where(x => x.IsGenericMethodDefinition && x.Name == "GetService" && x.GetParameters().Length == 0))
            {
                try
                {
                    return m.MakeGenericMethod(iCompilable).Invoke(serviceProvider, null);
                }
                catch (Exception ex) when (ex is TargetInvocationException || ex is ArgumentException)
                {
                    // Service not offered by this object; try the next GetService overload.
                }
            }

            return null;
        }

        internal static CompileResultSummary CompileViaICompilable(object iCompilable)
        {
            if (iCompilable is null)
            {
                return new CompileResultSummary
                {
                    State = "Error",
                    ErrorCount = 1,
                    WarningCount = 0,
                    Summary = "null ICompilable"
                };
            }

            var cm = iCompilable.GetType().GetMethod("Compile", Type.EmptyTypes);
            if (cm == null)
            {
                return new CompileResultSummary
                {
                    State = "Error",
                    ErrorCount = 1,
                    WarningCount = 0,
                    Summary = "no Compile()"
                };
            }

            var r = cm.Invoke(iCompilable, null);
            if (r == null)
            {
                return new CompileResultSummary
                {
                    State = "Unknown",
                    ErrorCount = 0,
                    WarningCount = 0,
                    Summary = "Compile() returned null"
                };
            }

            return SummarizeCompilerResult(r);
        }

        private static CompileResultSummary SummarizeCompilerResult(object result)
        {
            var state = (result.GetType().GetProperty("State")?.GetValue(result, null) ?? "?").ToString();
            var ec = result.GetType().GetProperty("ErrorCount");
            var errorCount = 0;
            if (ec != null)
            {
                var v = ec.GetValue(result, null);
                if (v is int intValue)
                {
                    errorCount = intValue;
                }
            }

            var wc = result.GetType().GetProperty("WarningCount");
            var warningCount = 0;
            if (wc != null)
            {
                var v = wc.GetValue(result, null);
                if (v is int intValue)
                {
                    warningCount = intValue;
                }
            }

            var messages = FlattenCompilerMessages(result, includeInfo: false, maxMessages: 50);
            var diagnoses = TiaCompileDiagnostics.Diagnose(messages);
            return new CompileResultSummary
            {
                State = state,
                ErrorCount = errorCount,
                WarningCount = warningCount,
                Summary = "State=" + state + ", ErrorCount=" + errorCount + ", WarningCount=" + warningCount,
                Messages = messages,
                Diagnoses = diagnoses.Count == 0 ? null : diagnoses,
                Hint = TiaCompileDiagnostics.Hint(errorCount, diagnoses)
            };
        }

        /// <summary>
        /// Error and warning messages of a CompilerResult tree (recursive <c>Messages</c>) as a flat list with the path of
        /// their ancestors, e.g. <c>PLC_1 &gt; Program blocks &gt; FB3</c>. Reflection based; works on any object exposing
        /// Messages / Path / Description / State.
        /// </summary>
        internal static List<object> FlattenCompilerMessages(object result, bool includeInfo, int maxMessages)
        {
            var messages = new List<object>();
            Flatten(result, string.Empty, includeInfo, maxMessages, messages);
            return messages;
        }

        private static void Flatten(object node, string parentPath, bool includeInfo, int maxMessages, List<object> messages)
        {
            if (!(node?.GetType().GetProperty("Messages")?.GetValue(node, null) is IEnumerable children))
            {
                return;
            }

            foreach (var child in children)
            {
                if (child == null || messages.Count >= maxMessages)
                {
                    return;
                }

                var type = child.GetType();
                var path = type.GetProperty("Path")?.GetValue(child, null) as string;
                var description = type.GetProperty("Description")?.GetValue(child, null) as string;
                var state = type.GetProperty("State")?.GetValue(child, null)?.ToString() ?? string.Empty;
                var fullPath = string.IsNullOrWhiteSpace(path) ? parentPath : (parentPath.Length == 0 ? path : parentPath + " > " + path);
                var relevant = includeInfo
                    || state.IndexOf("Error", StringComparison.OrdinalIgnoreCase) >= 0
                    || state.IndexOf("Warning", StringComparison.OrdinalIgnoreCase) >= 0;
                var hasChildren = child.GetType().GetProperty("Messages")?.GetValue(child, null) is IEnumerable nested && nested.Cast<object>().Any();
                if (relevant && !string.IsNullOrWhiteSpace(description) && !hasChildren)
                {
                    messages.Add(new { path = fullPath, state, description });
                }

                Flatten(child, fullPath, includeInfo, maxMessages, messages);
            }
        }

        internal sealed class CompileResultSummary
        {
            public string State { get; set; }
            public int ErrorCount { get; set; }
            public int WarningCount { get; set; }
            public string Summary { get; set; }
            public List<object> Messages { get; set; } = new List<object>();

            /// <summary>Known causes with the next tool call (<see cref="TiaCompileDiagnostics"/>); null when none.</summary>
            public List<object> Diagnoses { get; set; }

            public string Hint { get; set; }
        }
    }
}
