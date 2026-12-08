// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Guard of the WinCC Unified XML imports: a replace of existing content returns a plan with the
    /// differences and the direct calls that make them (applyAsDirect runs those), and an import only runs on a saved
    /// project, because a failing Openness import can end the TIA process.
    /// </summary>
    public static partial class TiaOpennessHmiUnifiedOperations
    {
        /// <summary>Most suggested calls and changed objects a plan lists.</summary>
        private const int MaxPlanEntries = 50;

        /// <summary>
        /// Refuses an import on a project with unsaved changes unless <paramref name="saveFirst"/> saves it first; returns
        /// whether it saved. A project whose state TIA does not report is imported as before.
        /// </summary>
        private static bool EnsureSavedBeforeImport(object tiaPortalInstance, Type tiaPortalType, string projectKey, bool saveFirst, string target)
        {
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            if (TiaOpennessProjectOperations.IsProjectModified(project) != true)
            {
                return false;
            }

            if (!saveFirst)
            {
                throw new TiaMcpException(
                    McpErrorCodes.ProjectUnsaved,
                    "The project has unsaved changes; importXml into " + target + " runs only on a saved project. Nothing was imported.",
                    "Pass saveFirst true to save the project first, or call TiaProject(save). A failing Openness import can end "
                    + "the TIA process, and unsaved work is lost then.",
                    details: new { unsavedChanges = true });
            }

            TiaOpennessProjectOperations.SaveProject(tiaPortalInstance, tiaPortalType, projectKey);
            return true;
        }

        /// <summary>
        /// The plan instead of a replace of a screen with items: what the file changes against the current screen, how
        /// long the import would take, and the direct calls (itemSet with names) that make the same changes. With
        /// <paramref name="applyAsDirect"/> those calls are run when every difference has one.
        /// </summary>
        private static object PlanScreenImport(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            object screen,
            XElement incoming,
            string screenName,
            string deviceKey,
            int existingItemCount,
            bool applyAsDirect,
            string roundTripHint)
        {
            var stopwatch = Stopwatch.StartNew();
            var current = BuildScreenXml(screen, out _, out _);
            var diff = HmiUnifiedXmlDiff.Compare(current, incoming, "ScreenItems");
            var compareSeconds = (int)Math.Round(stopwatch.Elapsed.TotalSeconds);
            var calls = SuggestScreenCalls(diff, screenName, deviceKey);
            var notDirect = NotDirectChanges(diff);
            var changeCount = diff.Changed.Sum(o => o.Changes.Count);
            var importSeconds = HmiXmlImportPolicy.EstimateScreenImportSeconds(diff.IncomingCount);
            var directSeconds = HmiXmlImportPolicy.EstimateDirectSeconds(calls.Sum(c => c.Names.Count));

            if (applyAsDirect)
            {
                if (!diff.HasChanges)
                {
                    return new { imported = false, appliedAsDirect = true, screenName, summary = "The file matches the screen; nothing to change." };
                }

                if (!diff.AllDirect || diff.OwnerChanges.Count > 0)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.InvalidArgument,
                        "applyAsDirect needs differences that direct calls can make; this file also changes: "
                        + string.Join(", ", notDirect.Take(10)) + (notDirect.Count > 10 ? ", ..." : string.Empty) + ". Nothing was changed.",
                        "Make those changes with the operations of TiaHmiUnified(help, topic=" + HmiXmlImportPolicy.HelpTopic
                        + "), or replace the whole screen with confirmReplace true.",
                        details: new { notDirect });
                }

                return ApplyScreenChangesDirectly(tiaPortalInstance, tiaPortalType, projectKey, screen, screenName, diff);
            }

            string suggestion;
            if (!diff.HasChanges)
            {
                suggestion = "The file matches the current screen; an import would change nothing.";
            }
            else if (diff.AllDirect && diff.OwnerChanges.Count == 0)
            {
                suggestion = diff.Changed.Count + " item(s) differ only in " + string.Join(", ", diff.ChangedProperties.Take(8))
                    + (diff.ChangedProperties.Count > 8 ? ", ..." : string.Empty) + ": use the " + calls.Count
                    + " suggestedCalls (itemSet with names, about " + directSeconds + " s; TiaBatch runs them in one request) or "
                    + "repeat this call with applyAsDirect true, instead of replacing the screen (about " + importSeconds + " s).";
            }
            else
            {
                suggestion = "The file changes things no single itemSet writes (" + string.Join(", ", notDirect.Take(8))
                    + (notDirect.Count > 8 ? ", ..." : string.Empty) + "). Make them with the operations of TiaHmiUnified(help, topic="
                    + HmiXmlImportPolicy.HelpTopic + ") where possible; confirmReplace true replaces the whole screen (about "
                    + importSeconds + " s, other users' changes since the export are lost).";
            }

            return new
            {
                imported = false,
                wouldReplace = true,
                screenName,
                existingItemCount,
                xmlItemCount = diff.IncomingCount,
                estimatedDurationS = importSeconds,
                estimatedDirectDurationS = calls.Count > 0 ? (int?)directSeconds : null,
                compareDurationS = compareSeconds,
                changedItems = diff.Changed.Count,
                unchangedItems = diff.UnchangedCount,
                addedItems = diff.Added,
                removedItems = diff.Removed,
                changedProperties = diff.ChangedProperties,
                screenChanges = diff.OwnerChanges.Select(c => c.Property).ToList(),
                allDirect = diff.HasChanges && diff.AllDirect && diff.OwnerChanges.Count == 0,
                notDirect,
                changes = diff.Changed.Take(MaxPlanEntries).Select(o => new
                {
                    name = o.Name,
                    properties = o.Changes.Select(c => c.Language == null ? c.Property : c.Property + " (" + c.Language + ")").ToList()
                }).ToList(),
                suggestedCalls = calls.Take(MaxPlanEntries).Select(c => c.ToCall()).ToList(),
                suggestion,
                hint = (roundTripHint == null ? string.Empty : roundTripHint + " ")
                    + "Nothing was changed. confirmReplace true replaces the screen as the file describes it.",
                truncated = diff.Changed.Count > MaxPlanEntries || calls.Count > MaxPlanEntries
            };
        }

        /// <summary>Runs the itemSet assignments of a diff whose changes are all direct; one result per item.</summary>
        private static object ApplyScreenChangesDirectly(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            object screen,
            string screenName,
            HmiUnifiedXmlDiff.Result diff)
        {
            object project = null;
            var screenItems = GetProperty(screen, "ScreenItems");
            var results = new List<object>();
            var applied = 0;
            var failed = 0;
            for (var i = 0; i < diff.Changed.Count; i++)
            {
                var objectChanges = diff.Changed[i];
                TiaMcpCallContext.ReportProgress(i, diff.Changed.Count, objectChanges.Name);
                if (TiaMcpCallContext.StopRequested())
                {
                    results.AddRange(diff.Changed.Skip(i).Select(o => (object)new { name = o.Name, status = "skipped", errorCode = McpErrorCodes.Cancelled }));
                    break;
                }

                var item = InvokeFind(screenItems, objectChanges.Name);
                var itemErrors = new List<object>();
                foreach (var change in objectChanges.Changes)
                {
                    try
                    {
                        if (change.Language != null)
                        {
                            project = project ?? TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
                            SetMultilingualTextProperty(item, change.Property, change.Value, ResolveProjectLanguage(project, change.Language));
                        }
                        else if (IsInterfaceAssignment(change.Property))
                        {
                            SetInterfacePropertyValue(item, change.Property, change.Value);
                        }
                        else
                        {
                            SetAttributePath(item, change.Property, change.Value);
                        }

                        applied++;
                    }
                    catch (Exception ex)
                    {
                        var error = McpErrorMapper.Map(ex);
                        if (error.Code == McpErrorCodes.SessionLost)
                        {
                            throw;
                        }

                        itemErrors.Add(new { property = change.Property, errorCode = error.Code, message = error.Message });
                        failed++;
                    }
                }

                results.Add(itemErrors.Count == 0
                    ? (object)new { name = objectChanges.Name, status = "ok", properties = objectChanges.Changes.Select(c => c.Property).ToList() }
                    : new { name = objectChanges.Name, status = "error", errors = itemErrors });
            }

            TiaMcpCallContext.ReportProgress(diff.Changed.Count, diff.Changed.Count, null);
            return new
            {
                imported = false,
                appliedAsDirect = true,
                screenName,
                changedItems = diff.Changed.Count,
                appliedChanges = applied,
                failedChanges = failed,
                partial = failed > 0,
                summary = applied + " propert" + (applied == 1 ? "y" : "ies") + " on " + diff.Changed.Count + " item(s) written directly"
                    + (failed > 0 ? ", " + failed + " failed (see results)" : string.Empty) + "; the screen was not replaced.",
                results
            };
        }

        /// <summary>Changes no single itemSet/set call makes, as property names with the object they belong to.</summary>
        private static List<string> NotDirectChanges(HmiUnifiedXmlDiff.Result diff)
        {
            var list = new List<string>();
            list.AddRange(diff.Added.Select(n => n + " (new item)"));
            list.AddRange(diff.Removed.Select(n => n + " (item not in the file)"));
            list.AddRange(diff.OwnerChanges.Where(c => !c.Direct).Select(c => "screen: " + c.Property));
            list.AddRange(diff.Changed.SelectMany(o => o.Changes.Where(c => !c.Direct).Select(c => o.Name + ": " + c.Property)));
            return list;
        }

        /// <summary>One itemSet per property, value and language, over all items that get it (names).</summary>
        private static List<SuggestedCall> SuggestScreenCalls(HmiUnifiedXmlDiff.Result diff, string screenName, string deviceKey)
        {
            var calls = new List<SuggestedCall>();
            foreach (var objectChanges in diff.Changed)
            {
                foreach (var change in objectChanges.Changes.Where(c => c.Direct))
                {
                    var call = calls.FirstOrDefault(c => c.Attribute == change.Property && c.Value == change.Value && c.Language == change.Language);
                    if (call == null)
                    {
                        call = new SuggestedCall
                        {
                            Device = deviceKey,
                            ScreenName = screenName,
                            Attribute = change.Property,
                            Value = change.Value,
                            Language = change.Language
                        };
                        calls.Add(call);
                    }

                    call.Names.Add(objectChanges.Name);
                }
            }

            return calls;
        }

        private sealed class SuggestedCall
        {
            public string Device;
            public string ScreenName;
            public string Attribute;
            public string Value;
            public string Language;
            public readonly List<string> Names = new List<string>();

            public Dictionary<string, object> ToCall()
            {
                var call = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["tool"] = "TiaHmiUnified",
                    ["operation"] = "itemSet",
                    ["objectKind"] = "screen"
                };
                if (!string.IsNullOrWhiteSpace(Device))
                {
                    call["device"] = Device.Trim();
                }

                call["screenName"] = ScreenName;
                if (Names.Count == 1)
                {
                    call["name"] = Names[0];
                }
                else
                {
                    call["names"] = Names.ToList();
                }

                call["attribute"] = Attribute;
                call["value"] = Value;
                if (!string.IsNullOrEmpty(Language))
                {
                    call["language"] = Language;
                }

                return call;
            }
        }

        /// <summary>
        /// The plan instead of a replace of a tag table with tags: what the file changes, and one set/tag call per changed
        /// tag (attributes) for the direct way. Tags are not changed by the plan.
        /// </summary>
        private static object PlanTagTableImport(object table, XElement incoming, string tableName, string deviceKey, bool includeAlarms, string roundTripHint)
        {
            var current = BuildTagTableXml(table);
            var diff = HmiUnifiedXmlDiff.Compare(current, incoming, "HmiTagComposition", new[] { "HmiDiscreteAlarmComposition" });
            var calls = new List<object>();
            foreach (var tag in diff.Changed)
            {
                var direct = tag.Changes.Where(c => c.Direct && c.Language == null).ToList();
                if (direct.Count == 0)
                {
                    continue;
                }

                var call = new Dictionary<string, object>(StringComparer.Ordinal)
                {
                    ["tool"] = "TiaHmiUnified",
                    ["operation"] = "set",
                    ["objectKind"] = "tag"
                };
                if (!string.IsNullOrWhiteSpace(deviceKey))
                {
                    call["device"] = deviceKey.Trim();
                }

                call["name"] = tag.Name;
                call["tagTable"] = tableName;
                call["attributes"] = direct.ToDictionary(c => c.Property, c => (object)c.Value, StringComparer.Ordinal);
                calls.Add(call);
            }

            var createCalls = diff.Added.Select(n => (object)new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["tool"] = "TiaHmiUnified",
                ["operation"] = "create",
                ["objectKind"] = "tag",
                ["name"] = n,
                ["tagTable"] = tableName
            }).ToList();
            var notDirect = diff.Changed.SelectMany(o => o.Changes.Where(c => !c.Direct || c.Language != null).Select(c => o.Name + ": " + c.Property))
                .Concat(diff.Removed.Select(n => n + " (tag not in the file)"))
                .ToList();
            var importSeconds = HmiXmlImportPolicy.EstimateTagTableImportSeconds(diff.IncomingCount);
            return new
            {
                imported = false,
                wouldReplace = true,
                tagTable = tableName,
                existingTagCount = diff.ExistingCount,
                xmlTagCount = diff.IncomingCount,
                estimatedDurationS = importSeconds,
                changedTags = diff.Changed.Count,
                unchangedTags = diff.UnchangedCount,
                addedTags = diff.Added,
                removedTags = diff.Removed,
                changedProperties = diff.ChangedProperties,
                notDirect,
                alarmsCompared = false,
                suggestedCalls = calls.Concat(createCalls).Take(MaxPlanEntries).ToList(),
                suggestion = !diff.HasChanges
                    ? "The file matches the tag table; an import would change nothing" + (includeAlarms ? " in its tags (alarms were not compared)." : ".")
                    : "Use the suggestedCalls (set/tag with attributes, create/tag for new tags; TiaBatch runs up to 50 in one request) "
                        + "instead of replacing the table" + (notDirect.Count > 0 ? "; not covered: " + string.Join(", ", notDirect.Take(8)) : string.Empty) + ".",
                hint = (roundTripHint == null ? string.Empty : roundTripHint + " ")
                    + "Nothing was changed. confirmReplace true deletes the table and creates it again from the file.",
                truncated = calls.Count + createCalls.Count > MaxPlanEntries
            };
        }

        /// <summary>The custom XML of a tag table (without alarms) as exportXml writes it; also the base of the import plan.</summary>
        private static XElement BuildTagTableXml(object table)
        {
            var root = HmiUnifiedXmlFormat.CreateDocumentRoot(HmiUnifiedXmlFormat.TagTableRootName);
            var ctx = new HmiUnifiedXmlExportContext();
            ExportEngineeringObjectXml(table, root, ctx);

            var tagsElement = new XElement("HmiTagComposition");
            root.Add(tagsElement);
            foreach (var tag in EnumerateComposition(GetProperty(table, "Tags")))
            {
                var tagElement = new XElement("HmiTag");
                tagsElement.Add(tagElement);
                ExportEngineeringObjectXml(tag, tagElement, ctx);
            }

            return root;
        }
    }
}
