// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Text changes on PLC objects with texts formulated by the client AI in context (never by pattern replacement):
    /// <c>setText</c> writes one title or comment through the Openness API; <c>textEdit</c> applies many explicit edits
    /// (API for block title/comment and tag comments, SimaticML round trip with backup for network and interface
    /// texts), with a dry run by default.
    /// </summary>
    public static partial class TiaOpennessPlcSoftwareOperations
    {
        private const string LibraryTypeInstanceInfoTypeName = "Siemens.Engineering.Library.Types.LibraryTypeInstanceInfo";

        public static object SetPlcText(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string objectKind,
            string name,
            string groupPath,
            string tagName,
            string field,
            string text,
            string culture,
            bool dryRun)
        {
            var kind = KindByName(objectKind);
            if (string.IsNullOrWhiteSpace(name))
            {
                throw new ArgumentException("args.name is required for " + kind.BridgeMethodPrefix + ".text.set.");
            }

            if (text == null)
            {
                throw new ArgumentException("args.text is required (use an empty string to clear the text).");
            }

            var fieldName = NormalizeField(field, kind);
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, kind.BridgeMethodPrefix + ".text.set", out var deviceName);
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _);
            var cultureName = string.IsNullOrWhiteSpace(culture) ? PlcMultilingualText.EditingCulture(project) : culture.Trim();
            var startGroup = ResolveGroupByPath(sw, groupPath, kind);
            var item = FindItemRecursive(startGroup, name.Trim(), kind, out var foundGroupPath, NormalizeGroupPath(groupPath))
                ?? throw new TiaMcpException(McpErrorCodes.NotFound, kind.Kind + " not found: " + name.Trim() + ".", "TiaPlcSoftware(list) shows the names.");
            if (TryGetNullableBool(item, "IsKnowHowProtected") == true)
            {
                throw new TiaMcpException(McpErrorCodes.KnowHowProtected, kind.Kind + " '" + name.Trim() + "' is know-how protected.");
            }

            var target = item;
            if (ReferenceEquals(kind, TagTableKind))
            {
                if (string.IsNullOrWhiteSpace(tagName))
                {
                    throw new ArgumentException("args.tagName is required for objectKind tagTable (the tag whose comment is set).");
                }

                target = FindTag(item, tagName.Trim())
                    ?? throw new TiaMcpException(McpErrorCodes.NotFound, "Tag not found in " + name.Trim() + ": " + tagName.Trim() + ".");
            }

            if (target.GetType().GetProperty(fieldName, BindingFlags.Instance | BindingFlags.Public) == null)
            {
                // PlcBlock.Title and PlcBlock.Comment exist in Openness from V21 (V19/V20 DLLs compared).
                throw new TiaMcpException(
                    McpErrorCodes.NotSupportedInVersion,
                    "TIA Portal " + (TiaOpennessInstallPaths.LoadedInstallation?.VersionLabel ?? "of this instance") + " Openness has no "
                    + fieldName + " on " + target.GetType().Name + ".",
                    "Set it in the block source instead (TiaPlcSoftware(documentWrite) or import), or use a newer TIA Portal version.");
            }

            var mlt = GetProperty(target, fieldName)
                ?? throw new TiaMcpException(McpErrorCodes.OperationNotSupported, target.GetType().Name + " has no " + fieldName + ".");
            var consistentBefore = TryGetNullableBool(item, "IsConsistent");
            var before = PlcMultilingualText.Read(mlt);
            if (!before.ContainsKey(cultureName))
            {
                throw new ArgumentException("Culture '" + cultureName + "' is not a project language. Available: " + string.Join(", ", before.Keys)
                    + ". TiaProject(languageSet, add) adds a project language.");
            }

            var oldText = before[cultureName];
            var changed = !string.Equals(oldText, text, StringComparison.Ordinal);
            if (changed && !dryRun)
            {
                TiaOpennessDeviceOperations.RunWithOpennessProjectWriteTransactionIfAny(
                    tiaPortalInstance,
                    project,
                    "TiaMcp setText",
                    () => PlcMultilingualText.TrySet(mlt, cultureName, text, out _));
            }

            return new
            {
                kind = kind.Kind,
                device = deviceName,
                name = name.Trim(),
                groupPath = foundGroupPath,
                tagName = string.IsNullOrWhiteSpace(tagName) ? null : tagName.Trim(),
                field = fieldName.ToLowerInvariant(),
                culture = cultureName,
                oldText,
                newText = text,
                changed,
                dryRun,
                isConsistentBefore = consistentBefore,
                isConsistentAfter = TryGetNullableBool(item, "IsConsistent")
            };
        }

        /// <summary>
        /// Applies explicit text edits (complete new texts formulated by the client AI in context) to many objects. Every
        /// edit names its location as reported by textSearch and the exact current text (before); locations whose text
        /// changed meanwhile are reported as mismatch and left untouched. Nothing is derived by pattern replacement.
        /// </summary>
        public static object EditPlcTexts(
            object tiaPortalInstance,
            Type tiaPortalType,
            string projectKey,
            string deviceKey,
            string objectKind,
            string edits,
            bool dryRun,
            bool compileAfter)
        {
            var kind = KindByName(objectKind);
            if (ReferenceEquals(kind, TypeKind))
            {
                throw new ArgumentException("textEdit supports objectKind block and tagTable; use setText for PLC data types.");
            }

            var editList = ParseEdits(edits);
            var method = kind.BridgeMethodPrefix + ".text.edit";
            var sw = ResolvePlcSoftware(tiaPortalInstance, tiaPortalType, projectKey, deviceKey, method, out var deviceName);
            EnsurePlcOffline(sw, tiaPortalType, deviceName);
            var project = TiaOpennessProjectOperations.ResolveOpenProject(tiaPortalInstance, tiaPortalType, projectKey, out _, out var localSession);
            var editingCulture = PlcMultilingualText.EditingCulture(project);
            var warnings = new List<string>();
            if (localSession != null && !dryRun)
            {
                warnings.Add("Multiuser local session: check in the changed objects to the server after review.");
            }

            var root = ResolveGroupByPath(sw, null, kind);
            var refs = CollectObjectRefs(root, string.Empty, kind, recursive: true)
                .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            // One backup folder per TIA process and second, so parallel instances do not share one.
            var backupDirectory = Path.Combine(
                Path.GetTempPath(),
                "TiaMcpXE",
                "backups",
                DateTime.Now.ToString("yyyyMMdd-HHmmss") + (TiaMcpCallContext.TiaProcessId is int pid ? "-tia" + pid : string.Empty));
            var objects = new List<Dictionary<string, object>>();
            // Code blocks first: importing a DB makes the blocks that use it inconsistent until the next compile.
            var byObject = editList
                .GroupBy(e => e.Object.Trim(), StringComparer.OrdinalIgnoreCase)
                .OrderBy(g => EditOrder(refs.TryGetValue(g.Key, out var known) ? known.ObjectType : null))
                .ToList();
            var imported = 0;
            string abortReason = null;
            var deferred = new List<(IGrouping<string, SimaticMlTextEdit> Group, PlcObjectRef Ref)>();
            var retryInconsistent = !dryRun && compileAfter && ReferenceEquals(kind, BlockKind);

            void Process(IGrouping<string, SimaticMlTextEdit> group, PlcObjectRef r, bool allowDefer)
            {
                var skipReason = abortReason ?? EditSkipReason(r, tiaPortalType);
                if (skipReason == McpErrorCodes.NotConsistent && allowDefer)
                {
                    // Possibly made inconsistent by an import earlier in this run: retry after one compile.
                    deferred.Add((group, r));
                    return;
                }

                if (skipReason != null)
                {
                    objects.Add(EditOutcome(r.Name, r, null, "skipped", skipReason, group.Select(e => Rejected(e, "skipped", null))));
                    return;
                }

                try
                {
                    var outcome = ReferenceEquals(kind, TagTableKind)
                        ? EditTagTable(tiaPortalInstance, project, r, group.ToList(), editingCulture, dryRun)
                        : EditBlock(tiaPortalInstance, tiaPortalType, project, sw, r, group.ToList(), editingCulture, dryRun, backupDirectory);
                    if ((string)outcome["method"] == "xmlImport" && (string)outcome["status"] == "changed")
                    {
                        imported++;
                    }

                    objects.Add(outcome);
                }
                catch (Exception ex)
                {
                    var error = McpErrorMapper.Map(ex);
                    var failed = EditOutcome(r.Name, r, null, "error", error.Code, group.Select(e => Rejected(e, "error", null)));
                    failed["message"] = error.Message;
                    objects.Add(failed);
                    if (error.Code == McpErrorCodes.OnlineMode || error.Code == McpErrorCodes.SessionLost)
                    {
                        abortReason = error.Code;
                    }
                }
            }

            object Compile()
            {
                var compilable = TiaOpennessProjectOperations.GetCompilableService(sw, TiaOpennessProjectOperations.ResolveCompilableType(tiaPortalType.Assembly));
                if (compilable == null)
                {
                    return null;
                }

                var result = TiaOpennessProjectOperations.CompileViaICompilable(compilable);
                return new { state = result.State, errorCount = result.ErrorCount, warningCount = result.WarningCount, messages = result.Messages, diagnoses = result.Diagnoses, hint = result.Hint };
            }

            for (var i = 0; i < byObject.Count; i++)
            {
                var group = byObject[i];
                TiaMcpCallContext.ReportProgress(i, byObject.Count, group.Key);
                if (abortReason == null && TiaMcpCallContext.StopRequested())
                {
                    abortReason = McpErrorCodes.Cancelled;
                }

                if (!refs.TryGetValue(group.Key, out var r))
                {
                    objects.Add(EditOutcome(group.Key, null, null, "skipped", McpErrorCodes.NotFound, group.Select(e => Rejected(e, "notFound", null))));
                    continue;
                }

                Process(group, r, allowDefer: retryInconsistent);
            }

            object compile = null;
            var importedBeforeRetry = imported;
            if (deferred.Count > 0)
            {
                if (importedBeforeRetry > 0 && abortReason == null)
                {
                    compile = Compile();
                }

                foreach (var (group, r) in deferred)
                {
                    Process(group, r, allowDefer: false);
                }
            }

            TiaMcpCallContext.ReportProgress(byObject.Count, byObject.Count, null);
            if (!dryRun && compileAfter && (imported > importedBeforeRetry || (imported > 0 && compile == null)))
            {
                compile = Compile();
            }

            if (!dryRun && imported > 0)
            {
                foreach (var outcome in objects.Where(o => (string)o["status"] == "changed"))
                {
                    var current = FindItemRecursive(root, (string)outcome["name"], kind, out _, string.Empty);
                    outcome["isConsistentAfter"] = current == null ? (bool?)null : TryGetNullableBool(current, "IsConsistent");
                }
            }

            var allEdits = objects.SelectMany(o => (List<object>)o["edits"]).Select(e => (string)e.GetType().GetProperty("status").GetValue(e)).ToList();
            return new
            {
                kind = kind.Kind,
                device = deviceName,
                dryRun,
                editCount = editList.Count,
                applied = allEdits.Count(s => s == "applied"),
                planned = allEdits.Count(s => s == "planned"),
                mismatch = allEdits.Count(s => s == "mismatch"),
                notFound = allEdits.Count(s => s == "notFound"),
                rejected = allEdits.Count(s => s == "rejected" || s == "skipped" || s == "error"),
                backupDirectory = !dryRun && imported > 0 ? backupDirectory : null,
                compile,
                warnings,
                objects,
                hint = dryRun
                    ? "Dry run: nothing changed. Fix mismatch/notFound edits, then repeat with dryRun false after approval."
                    : null
            };
        }

        /// <summary>Block edits: title/comment only through the API, otherwise SimaticML round trip with backup.</summary>
        private static Dictionary<string, object> EditBlock(
            object tiaPortalInstance,
            Type tiaPortalType,
            object project,
            object plcSoftware,
            PlcObjectRef r,
            List<SimaticMlTextEdit> edits,
            string editingCulture,
            bool dryRun,
            string backupDirectory)
        {
            var apiOnly = edits.All(e => IsBlockLevelScope(e));
            if (apiOnly)
            {
                var results = new List<SimaticMlTextEditResult>();
                TiaOpennessDeviceOperations.RunWithOpennessProjectWriteTransactionIfAny(tiaPortalInstance, project, "TiaMcp textEdit", () =>
                {
                    foreach (var edit in edits)
                    {
                        var scope = SimaticMlTextEditor.ScopeOf(edit.Location) ?? edit.Scope;
                        var mlt = GetProperty(r.Item, scope == "title" ? "Title" : "Comment");
                        results.Add(EditMultilingual(mlt, edit, editingCulture, dryRun));
                    }

                    return null;
                });
                return EditOutcome(r.Name, r, "api", Status(results, dryRun), null, results.Select(ToJson));
            }

            // Network and interface texts are only reachable through SimaticML: fresh export (kept as backup when
            // applying), explicit edits checked against the current texts, import Override into the same folder.
            var directory = dryRun ? Path.Combine(Path.GetTempPath(), "TiaMcpXE", "work") : backupDirectory;
            Directory.CreateDirectory(directory);
            var exported = Path.Combine(directory, dryRun ? Guid.NewGuid().ToString("N") + ".xml" : PlcExportTargetResolver.FileNameFor(r.Name));
            ExportItemToFile(r.Item, exported, ResolveExportOptionsValue(tiaPortalType, r.Item, null));
            XDocument document;
            try
            {
                using (var reader = XmlReader.Create(exported, new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit }))
                {
                    document = XDocument.Load(reader, LoadOptions.PreserveWhitespace);
                }
            }
            finally
            {
                if (dryRun)
                {
                    File.Delete(exported);
                }
            }

            var xmlResults = SimaticMlTextEditor.Apply(document, edits, dryRun);
            var outcome = EditOutcome(r.Name, r, "xmlImport", Status(xmlResults, dryRun), null, xmlResults.Select(ToJson));
            if (dryRun || xmlResults.All(x => x.Status != "applied"))
            {
                return outcome;
            }

            var rewritten = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "work", Guid.NewGuid().ToString("N") + ".xml");
            Directory.CreateDirectory(Path.GetDirectoryName(rewritten));
            using (var writer = XmlWriter.Create(rewritten, new XmlWriterSettings { Encoding = new UTF8Encoding(true), Indent = false }))
            {
                document.Save(writer);
            }

            try
            {
                ImportFileIntoGroup(tiaPortalType, ResolveGroupByPath(plcSoftware, r.GroupPath, BlockKind), BlockKind, rewritten);
            }
            finally
            {
                File.Delete(rewritten);
            }

            outcome["backupPath"] = exported;
            return outcome;
        }

        /// <summary>Tag comments are written through the API (PlcTag.Comment); no import needed.</summary>
        private static Dictionary<string, object> EditTagTable(
            object tiaPortalInstance,
            object project,
            PlcObjectRef r,
            List<SimaticMlTextEdit> edits,
            string editingCulture,
            bool dryRun)
        {
            var results = new List<SimaticMlTextEditResult>();
            TiaOpennessDeviceOperations.RunWithOpennessProjectWriteTransactionIfAny(tiaPortalInstance, project, "TiaMcp textEdit", () =>
            {
                foreach (var edit in edits)
                {
                    var location = edit.Location?.Trim() ?? string.Empty;
                    var tag = location.StartsWith("tag ", StringComparison.OrdinalIgnoreCase)
                        ? FindTagOrConstant(r.Item, location.Substring(4).Trim())
                        : null;
                    results.Add(tag == null
                        ? new SimaticMlTextEditResult { Edit = edit, Status = "notFound" }
                        : EditMultilingual(GetProperty(tag, "Comment"), edit, editingCulture, dryRun));
                }

                return null;
            });
            return EditOutcome(r.Name, r, "api", Status(results, dryRun), null, results.Select(ToJson));
        }

        private static SimaticMlTextEditResult EditMultilingual(object mlt, SimaticMlTextEdit edit, string editingCulture, bool dryRun)
        {
            var culture = string.IsNullOrWhiteSpace(edit.Culture) ? editingCulture : edit.Culture.Trim();
            var texts = mlt == null ? new Dictionary<string, string>() : PlcMultilingualText.Read(mlt);
            if (!texts.TryGetValue(culture ?? string.Empty, out var current))
            {
                return new SimaticMlTextEditResult { Edit = edit, Status = "notFound", Reason = "No text item for culture " + culture + "." };
            }

            if (!string.Equals(current.Replace("\r\n", "\n"), (edit.Before ?? string.Empty).Replace("\r\n", "\n"), StringComparison.Ordinal))
            {
                return new SimaticMlTextEditResult
                {
                    Edit = edit,
                    Status = "mismatch",
                    Current = current,
                    Reason = "The current text differs from before (changed in TIA meanwhile); search again and reformulate."
                };
            }

            if (!dryRun)
            {
                PlcMultilingualText.TrySet(mlt, culture, edit.After, out _);
            }

            return new SimaticMlTextEditResult { Edit = edit, Status = dryRun ? "planned" : "applied" };
        }

        /// <summary>Processing order for text edits: OB/FB/FC before data blocks and other objects.</summary>
        internal static int EditOrder(string objectType)
        {
            switch (objectType)
            {
                case "OB":
                case "FB":
                case "FC":
                    return 0;
                case null:
                    return 2;
                default:
                    return 1;
            }
        }

        private static bool IsBlockLevelScope(SimaticMlTextEdit edit)
        {
            var scope = SimaticMlTextEditor.ScopeOf(edit.Location) ?? edit.Scope;
            var location = edit.Location?.Trim() ?? string.Empty;
            return (scope == "title" || scope == "comment") && location.StartsWith("block ", StringComparison.OrdinalIgnoreCase);
        }

        private static string Status(List<SimaticMlTextEditResult> results, bool dryRun)
        {
            if (results.Any(r => r.Status == "applied"))
            {
                return "changed";
            }

            return dryRun && results.Any(r => r.Status == "planned") ? "planned" : "unchanged";
        }

        private static List<SimaticMlTextEdit> ParseEdits(string edits)
        {
            if (string.IsNullOrWhiteSpace(edits))
            {
                throw new ArgumentException("args.edits is required: JSON array of {object, location, culture, before, after} from textSearch hits.");
            }

            List<SimaticMlTextEdit> list;
            try
            {
                list = JsonSerializer.Deserialize<List<EditDto>>(edits, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
                    ?.Select(d => new SimaticMlTextEdit
                    {
                        Object = d.Object,
                        Location = d.Location,
                        Scope = d.Scope,
                        Culture = d.Culture,
                        Before = d.Before,
                        After = d.After
                    })
                    .ToList();
            }
            catch (JsonException ex)
            {
                throw new ArgumentException("edits must be a JSON array of {object, location, culture, before, after}: " + ex.Message);
            }

            if (list == null || list.Count == 0)
            {
                throw new ArgumentException("edits is empty.");
            }

            foreach (var edit in list)
            {
                if (string.IsNullOrWhiteSpace(edit.Object) || string.IsNullOrWhiteSpace(edit.Location) || edit.Before == null || edit.After == null)
                {
                    throw new ArgumentException("Every edit needs object, location, before and after (complete new text).");
                }
            }

            return list;
        }

        private sealed class EditDto
        {
            public string Object { get; set; }
            public string Location { get; set; }
            public string Scope { get; set; }
            public string Culture { get; set; }
            public string Before { get; set; }
            public string After { get; set; }
        }

        private static object ToJson(SimaticMlTextEditResult result)
        {
            return new
            {
                location = result.Edit.Location,
                culture = result.Edit.Culture,
                status = result.Status,
                before = result.Edit.Before,
                after = result.Edit.After,
                current = result.Current,
                reason = result.Reason
            };
        }

        private static object Rejected(SimaticMlTextEdit edit, string status, string reason)
        {
            return ToJson(new SimaticMlTextEditResult { Edit = edit, Status = status, Reason = reason });
        }

        private static Dictionary<string, object> EditOutcome(string name, PlcObjectRef r, string method, string status, string reason, IEnumerable<object> edits)
        {
            var outcome = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["name"] = name,
                ["status"] = status
            };
            if (r != null)
            {
                outcome["objectType"] = r.ObjectType;
                outcome["groupPath"] = r.GroupPath;
            }

            if (method != null)
            {
                outcome["method"] = method;
            }

            if (reason != null)
            {
                outcome["reason"] = reason;
            }

            outcome["edits"] = edits.ToList();
            return outcome;
        }

        private static object FindTagOrConstant(object tagTable, string name)
        {
            return FindTag(tagTable, name) ?? FindInComposition(tagTable, "UserConstants", name);
        }

        private static object FindInComposition(object owner, string composition, string name)
        {
            if (!(GetProperty(owner, composition) is IEnumerable items))
            {
                return null;
            }

            foreach (var item in items)
            {
                if (item != null && string.Equals(TiaOpennessProjectOperations.GetStringProperty(item, "Name"), name, StringComparison.OrdinalIgnoreCase))
                {
                    return item;
                }
            }

            return null;
        }

        /// <summary>
        /// Objects never edited: know-how protected, not compiled, instance DBs (texts come from the FB), F-blocks
        /// (safety program), and library-typed objects (an import would break the type link).
        /// </summary>
        private static string EditSkipReason(PlcObjectRef r, Type tiaPortalType)
        {
            var reason = FullContentSkipReason(r.Item);
            if (reason != null)
            {
                return reason;
            }

            if (r.ObjectType == "InstanceDB")
            {
                return "INSTANCE_DB";
            }

            var language = GetProperty(r.Item, "ProgrammingLanguage")?.ToString() ?? string.Empty;
            if (language.StartsWith("F_", StringComparison.OrdinalIgnoreCase))
            {
                return "SAFETY_BLOCK";
            }

            var typedInfo = tiaPortalType.Assembly.GetType(LibraryTypeInstanceInfoTypeName, false);
            if (typedInfo != null && TiaOpennessDeviceOperations.InvokeGetServiceAny(r.Item, typedInfo) != null)
            {
                return "LIBRARY_TYPED";
            }

            return null;
        }

        private static void ImportFileIntoGroup(Type tiaPortalType, object group, PlcObjectKindInfo kind, string file)
        {
            var composition = GetProperty(group, kind.ItemsProperty)
                ?? throw new InvalidOperationException("Composition '" + kind.ItemsProperty + "' not found on " + group.GetType().Name + ".");
            var importM = composition.GetType()
                .GetMethods(BindingFlags.Instance | BindingFlags.Public)
                .FirstOrDefault(m => m.Name == "Import" && m.GetParameters().Length == 2 && m.GetParameters()[0].ParameterType == typeof(FileInfo))
                ?? throw new InvalidOperationException(composition.GetType().Name + ".Import(FileInfo, ImportOptions) not found.");
            try
            {
                importM.Invoke(composition, new[] { new FileInfo(file), ResolveImportOptionsValue(tiaPortalType, composition, "Override") });
            }
            catch (TargetInvocationException tie) when (tie.InnerException != null)
            {
                var inner = TiaOpennessExceptionClassifier.Unwrap(tie.InnerException);
                throw new TiaMcpException(McpErrorCodes.ImportFailed, "Import failed: " + inner.Message, BuildSimaticMlImportHint(inner.Message, kind), inner);
            }
        }

        private static object FindTag(object tagTable, string tagName)
        {
            if (!(GetProperty(tagTable, "Tags") is IEnumerable tags))
            {
                return null;
            }

            foreach (var tag in tags)
            {
                if (tag != null && string.Equals(TiaOpennessProjectOperations.GetStringProperty(tag, "Name"), tagName, StringComparison.OrdinalIgnoreCase))
                {
                    return tag;
                }
            }

            return null;
        }

        private static string NormalizeField(string field, PlcObjectKindInfo kind)
        {
            var value = (field ?? string.Empty).Trim().ToLowerInvariant();
            if (ReferenceEquals(kind, TagTableKind))
            {
                if (value.Length > 0 && value != "comment")
                {
                    throw new ArgumentException("objectKind tagTable supports field comment (tag comment) only.");
                }

                return "Comment";
            }

            switch (value)
            {
                case "title":
                    return "Title";
                case "comment":
                    return "Comment";
                default:
                    throw new ArgumentException("args.field must be title or comment.");
            }
        }
    }
}
