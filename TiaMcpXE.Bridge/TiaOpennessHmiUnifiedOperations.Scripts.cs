// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// JavaScript of WinCC Unified screens: <c>scriptSearch</c> finds lines in event handlers, property event handlers and
    /// script dynamizations of screens and screen items; <c>scriptEdit</c> replaces explicit snippets in those scripts
    /// (ScriptCode / GlobalDefinitionAreaScriptCode) through SetAttribute, with a dry run by default.
    /// </summary>
    public static partial class TiaOpennessHmiUnifiedOperations
    {
        public const string ScriptFieldCode = "ScriptCode";
        public const string ScriptFieldGlobalDefinitions = "GlobalDefinitionAreaScriptCode";

        private const int DefaultScriptMaxHits = 500;
        private const int MaxScriptHitTextLength = 300;

        private static readonly string[] ScriptFields = { ScriptFieldCode, ScriptFieldGlobalDefinitions };

        /// <summary>
        /// One script of a screen: an event handler (<c>event:Tapped</c>), a property event handler
        /// (<c>propertyEvent:ProcessValue</c>) or a script dynamization (<c>dynamization:ProcessValue</c>) of the screen
        /// (<see cref="Item"/> empty) or of one screen item. <see cref="Owner"/> holds the script attributes.
        /// </summary>
        private sealed class HmiScriptSlot
        {
            public string Item;
            public string Handler;
            public object Owner;
        }

        private sealed class HmiScriptEdit
        {
            public string Screen;
            public string Item;
            public string Handler;
            public string Field;
            public string Before;
            public string After;
            public string Status;
            public string Reason;
            public List<string> ScriptWarnings;
        }

        private sealed class ScriptEditDto
        {
            public string Screen { get; set; }
            public string Item { get; set; }
            public string Handler { get; set; }
            public string Field { get; set; }
            public string Before { get; set; }
            public string After { get; set; }
        }

        public static object SearchScreenScripts(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string pattern,
            bool ignoreCase,
            string names,
            string groupPath,
            string nameFilter,
            bool recursive,
            int? maxHits)
        {
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.screen.script.search");
            return SearchScriptsCore(hmi, pattern, ignoreCase, names, groupPath, nameFilter, recursive, maxHits);
        }

        public static object EditScreenScripts(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string edits,
            bool dryRun)
        {
            var editList = ParseScriptEdits(edits);
            var hmi = ResolveHmiSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, "tia.project.hmi_unified.screen.script.edit");
            var warnings = new List<string>();
            Action<Action> write = work => work();
            if (!dryRun)
            {
                var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _, out var localSession);
                if (localSession != null)
                {
                    warnings.Add("Multiuser local session: check in the changed screens to the server after review.");
                }

                write = work => TiaOpennessDeviceOperations.RunWithOpennessProjectWriteTransactionIfAny(
                    tiaPortalInstance,
                    project,
                    "TiaMcp scriptEdit",
                    () =>
                    {
                        work();
                        return null;
                    });
            }

            return EditScriptsCore(hmi, editList, dryRun, write, warnings);
        }

        /// <summary>Line hits of <paramref name="pattern"/> in every script of the selected screens, grouped per screen.</summary>
        private static object SearchScriptsCore(
            object hmi,
            string pattern,
            bool ignoreCase,
            string names,
            string groupPath,
            string nameFilter,
            bool recursive,
            int? maxHits)
        {
            var regex = BuildScriptSearchRegex(pattern, ignoreCase);
            var hitLimit = maxHits.HasValue && maxHits.Value > 0 ? maxHits.Value : DefaultScriptMaxHits;
            var selected = SelectByName(CollectScreens(hmi, groupPath, recursive), s => s.Name, names, nameFilter, out var missing);
            var results = new List<object>();
            var hitCount = 0;
            var scriptCount = 0;
            var truncated = false;
            for (var i = 0; i < selected.Count && !truncated; i++)
            {
                var screen = selected[i];
                TiaMcpCallContext.ReportProgress(i, selected.Count, screen.Name);
                if (TiaMcpCallContext.StopRequested())
                {
                    break;
                }

                var hits = new List<object>();
                foreach (var slot in CollectScriptSlots(screen.Screen))
                {
                    foreach (var field in ScriptFields)
                    {
                        var code = ReadScriptField(slot.Owner, field);
                        if (string.IsNullOrEmpty(code))
                        {
                            continue;
                        }

                        scriptCount++;
                        var lines = code.Split('\n');
                        for (var lineIndex = 0; lineIndex < lines.Length; lineIndex++)
                        {
                            var line = lines[lineIndex].TrimEnd('\r');
                            var match = regex.Match(line);
                            if (!match.Success)
                            {
                                continue;
                            }

                            if (hitCount >= hitLimit)
                            {
                                truncated = true;
                                break;
                            }

                            var text = line.Trim();
                            var shortened = text.Length > MaxScriptHitTextLength;
                            hits.Add(new
                            {
                                item = slot.Item.Length == 0 ? null : slot.Item,
                                handler = slot.Handler,
                                field,
                                line = lineIndex + 1,
                                text = shortened ? text.Substring(0, MaxScriptHitTextLength) : text,
                                textShortened = shortened ? (bool?)true : null,
                                match = match.Value
                            });
                            hitCount++;
                        }
                    }
                }

                if (hits.Count > 0)
                {
                    results.Add(new { screen = screen.Name, groupPath = screen.GroupPath, hits });
                }
            }

            TiaMcpCallContext.ReportProgress(selected.Count, selected.Count, null);
            return new
            {
                pattern,
                ignoreCase,
                scannedScreens = selected.Count,
                scannedScripts = scriptCount,
                matchedScreens = results.Count,
                hitCount,
                truncated,
                missing,
                results
            };
        }

        /// <summary>
        /// Plans every edit against the current scripts (edits on one script apply in order), then writes each changed
        /// script once through <paramref name="write"/> unless <paramref name="dryRun"/>.
        /// </summary>
        private static object EditScriptsCore(object hmi, List<HmiScriptEdit> editList, bool dryRun, Action<Action> write, List<string> warnings)
        {
            var pending = new Dictionary<(object Owner, string Field), string>();
            var editsByTarget = new Dictionary<(object Owner, string Field), List<HmiScriptEdit>>();
            var slotsByScreen = new Dictionary<string, List<HmiScriptSlot>>(StringComparer.OrdinalIgnoreCase);
            foreach (var edit in editList)
            {
                if (!slotsByScreen.TryGetValue(edit.Screen, out var slots))
                {
                    var screen = FindScreen(hmi, edit.Screen);
                    slots = screen == null ? null : CollectScriptSlots(screen.Screen);
                    slotsByScreen[edit.Screen] = slots;
                }

                if (slots == null)
                {
                    Reject(edit, "notFound", "Screen not found (searched all screen groups).");
                    continue;
                }

                var slot = slots.FirstOrDefault(s =>
                    string.Equals(s.Item, edit.Item, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(s.Handler, edit.Handler, StringComparison.OrdinalIgnoreCase));
                if (slot == null)
                {
                    Reject(edit, "notFound", "No script " + edit.Handler + " on " + (edit.Item.Length == 0 ? "the screen" : "item '" + edit.Item + "'")
                        + "; TiaHmiUnified(scriptSearch, screen) lists item and handler of every script line.");
                    continue;
                }

                var key = (slot.Owner, edit.Field);
                if (!pending.TryGetValue(key, out var code))
                {
                    code = ReadScriptField(slot.Owner, edit.Field) ?? string.Empty;
                }

                var count = CountOccurrences(code, edit.Before);
                if (count == 0)
                {
                    Reject(edit, "mismatch", "before does not occur in " + edit.Field + " (script changed, or before is not an exact snippet).");
                    continue;
                }

                if (count > 1)
                {
                    Reject(edit, "ambiguous", "before occurs " + count + " times in " + edit.Field + "; extend it until it is unique.");
                    continue;
                }

                var index = code.IndexOf(edit.Before, StringComparison.Ordinal);
                pending[key] = code.Substring(0, index) + edit.After + code.Substring(index + edit.Before.Length);
                if (!editsByTarget.TryGetValue(key, out var targetEdits))
                {
                    targetEdits = new List<HmiScriptEdit>();
                    editsByTarget[key] = targetEdits;
                }

                targetEdits.Add(edit);
                edit.Status = "planned";
                var scriptWarnings = HmiUnifiedScriptCheck.FindSystemFunctionCallWarnings(edit.After);
                edit.ScriptWarnings = scriptWarnings.Count > 0 ? scriptWarnings : null;
            }

            if (!dryRun && pending.Count > 0)
            {
                write(() =>
                {
                    foreach (var change in pending)
                    {
                        string status;
                        string reason = null;
                        if (!TrySetAttributeWithInfos(change.Key.Owner, change.Key.Field, change.Value, out var error))
                        {
                            status = "failed";
                            reason = string.IsNullOrEmpty(error) ? change.Key.Field + " is not writable." : error;
                        }
                        else if (!string.Equals(ReadScriptField(change.Key.Owner, change.Key.Field), change.Value, StringComparison.Ordinal))
                        {
                            status = "failed";
                            reason = "Read-back of " + change.Key.Field + " differs from the written script.";
                        }
                        else
                        {
                            status = "applied";
                        }

                        foreach (var edit in editsByTarget[change.Key])
                        {
                            edit.Status = status;
                            edit.Reason = reason;
                        }
                    }
                });
            }

            int Count(string status) => editList.Count(e => e.Status == status);
            return new
            {
                dryRun,
                editCount = editList.Count,
                planned = Count("planned"),
                applied = Count("applied"),
                mismatch = Count("mismatch"),
                ambiguous = Count("ambiguous"),
                notFound = Count("notFound"),
                failed = Count("failed"),
                warnings,
                edits = editList.Select(e => new
                {
                    screen = e.Screen,
                    item = e.Item.Length == 0 ? null : e.Item,
                    handler = e.Handler,
                    field = e.Field,
                    status = e.Status,
                    before = e.Before,
                    after = e.After,
                    reason = e.Reason,
                    scriptWarnings = e.ScriptWarnings
                }).ToList()
            };
        }

        private static void Reject(HmiScriptEdit edit, string status, string reason)
        {
            edit.Status = status;
            edit.Reason = reason;
        }

        /// <summary>Scripts of the screen itself and of every screen item, in composition order.</summary>
        private static List<HmiScriptSlot> CollectScriptSlots(object screen)
        {
            var slots = new List<HmiScriptSlot>();
            AddScriptSlots(screen, string.Empty, slots);
            foreach (var item in EnumerateComposition(GetProperty(screen, "ScreenItems")))
            {
                AddScriptSlots(item, ObjectName(item), slots);
            }

            return slots;
        }

        private static void AddScriptSlots(object owner, string item, List<HmiScriptSlot> slots)
        {
            AddHandlerSlots(owner, "EventHandlers", "event:", "EventType", item, slots);
            AddHandlerSlots(owner, "PropertyEventHandlers", "propertyEvent:", "PropertyName", item, slots);
            foreach (var dynamization in EnumerateComposition(TryGetComposition(owner, "Dynamizations")))
            {
                if (!string.Equals(Convert.ToString(TryReadPropertyOrAttribute(dynamization, "DynamizationType")), "Script", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                slots.Add(new HmiScriptSlot
                {
                    Item = item,
                    Handler = "dynamization:" + Convert.ToString(TryReadPropertyOrAttribute(dynamization, "PropertyName")),
                    Owner = dynamization
                });
            }
        }

        private static void AddHandlerSlots(object owner, string compositionName, string prefix, string triggerAttribute, string item, List<HmiScriptSlot> slots)
        {
            foreach (var handler in EnumerateComposition(TryGetComposition(owner, compositionName)))
            {
                var script = TryGetOpennessAttributeObject(handler, "Script");
                if (!IsNestedEngineeringObject(script))
                {
                    continue;
                }

                slots.Add(new HmiScriptSlot
                {
                    Item = item,
                    Handler = prefix + Convert.ToString(TryReadPropertyOrAttribute(handler, triggerAttribute)),
                    Owner = script
                });
            }
        }

        private static string ReadScriptField(object owner, string field)
        {
            return GetEngineeringAttributeObject(owner, field) as string;
        }

        private static int CountOccurrences(string text, string snippet)
        {
            var count = 0;
            for (var index = text.IndexOf(snippet, StringComparison.Ordinal); index >= 0; index = text.IndexOf(snippet, index + 1, StringComparison.Ordinal))
            {
                count++;
            }

            return count;
        }

        private static Regex BuildScriptSearchRegex(string pattern, bool ignoreCase)
        {
            if (string.IsNullOrEmpty(pattern))
            {
                throw new ArgumentException("args.pattern is required (regular expression, e.g. OpenScreenInPopup).");
            }

            try
            {
                return new Regex(
                    pattern,
                    RegexOptions.CultureInvariant | (ignoreCase ? RegexOptions.IgnoreCase : RegexOptions.None),
                    TimeSpan.FromSeconds(2));
            }
            catch (ArgumentException ex)
            {
                throw new ArgumentException("Invalid pattern: " + ex.Message);
            }
        }

        private static List<HmiScriptEdit> ParseScriptEdits(string edits)
        {
            const string shape = "JSON array of {screen, item, handler, field, before, after}";
            if (string.IsNullOrWhiteSpace(edits))
            {
                throw new ArgumentException("args.edits is required: " + shape + " from TiaHmiUnified(scriptSearch, screen) hits.");
            }

            List<ScriptEditDto> dtos;
            try
            {
                dtos = JsonSerializer.Deserialize<List<ScriptEditDto>>(edits, new JsonSerializerOptions { PropertyNameCaseInsensitive = true });
            }
            catch (JsonException ex)
            {
                throw new ArgumentException("edits must be a " + shape + ": " + ex.Message);
            }

            if (dtos == null || dtos.Count == 0)
            {
                throw new ArgumentException("edits is empty.");
            }

            var list = new List<HmiScriptEdit>();
            foreach (var dto in dtos)
            {
                if (string.IsNullOrWhiteSpace(dto.Screen) || string.IsNullOrWhiteSpace(dto.Handler) || string.IsNullOrEmpty(dto.Before) || dto.After == null)
                {
                    throw new ArgumentException("Every edit needs screen, handler, a non-empty before and after (empty string removes the snippet).");
                }

                var field = string.IsNullOrWhiteSpace(dto.Field)
                    ? ScriptFieldCode
                    : ScriptFields.FirstOrDefault(f => string.Equals(f, dto.Field.Trim(), StringComparison.OrdinalIgnoreCase))
                        ?? throw new ArgumentException("field must be " + ScriptFieldCode + " or " + ScriptFieldGlobalDefinitions + ".");
                list.Add(new HmiScriptEdit
                {
                    Screen = dto.Screen.Trim(),
                    Item = (dto.Item ?? string.Empty).Trim(),
                    Handler = dto.Handler.Trim(),
                    Field = field,
                    Before = dto.Before,
                    After = dto.After
                });
            }

            return list;
        }
    }
}
