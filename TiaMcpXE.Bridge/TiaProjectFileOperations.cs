// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>What the session router knows about a project file that a TIA Portal instance has open.</summary>
    public sealed class TiaProjectFileOpenState
    {
        /// <summary>TIA Portal process that has the project open.</summary>
        public int ProcessId { get; set; }

        /// <summary>TIA version label of that process (e.g. V21); null when not known.</summary>
        public string Version { get; set; }

        /// <summary>Path of the open project as TIA Portal reports it.</summary>
        public string ProjectPath { get; set; }

        /// <summary>True when this server has a session with the process (needed to ask and to save).</summary>
        public bool SessionAttached { get; set; }

        /// <summary>ProjectBase.IsModified; null when not known (no session, TIA Portal busy).</summary>
        public bool? UnsavedChanges { get; set; }

        /// <summary>Why <see cref="UnsavedChanges"/> is not known; null otherwise.</summary>
        public string Note { get; set; }
    }

    /// <summary>The TIA side of TiaProjectFile, provided by <see cref="TiaSessionRouter"/>.</summary>
    public interface ITiaProjectFileHost
    {
        /// <summary>The instance that has the project in <paramref name="projectDirectory"/> open; null when none has.</summary>
        Task<TiaProjectFileOpenState> FindOpenProjectAsync(string projectDirectory, CancellationToken cancellationToken);

        /// <summary>Saves the open project in its TIA Portal instance (TiaProject(save)).</summary>
        Task SaveAsync(TiaProjectFileOpenState open, CancellationToken cancellationToken);

        /// <summary>Path of the only project open in the calling client's bound instance; null without one.</summary>
        Task<string> TryGetBoundProjectPathAsync(CancellationToken cancellationToken);
    }

    /// <summary>
    /// TiaProjectFile: reads TIA project files without TIA Portal. The read itself runs in TiaMcpXE.OfflineReader.exe
    /// (<see cref="OfflineReaderClient"/>); this class checks the paths, asks the router whether a TIA Portal instance
    /// has the project open (unsavedChanges, saveFirst) and builds the result. It runs in the MCP host, independent of
    /// any TIA session.
    /// </summary>
    public sealed class TiaProjectFileOperations : IDisposable
    {
        /// <summary>Prefix of the bridge methods of TiaProjectFile.</summary>
        public const string MethodPrefix = "projectfile.";
        private const int MaxTimeoutSeconds = 600;

        private readonly OfflineReaderClient _reader;

        public TiaProjectFileOperations(OfflineReaderClient reader = null)
        {
            _reader = reader ?? new OfflineReaderClient();
        }

        public OfflineReaderClient Reader => _reader;

        /// <summary>Runs one projectfile.* bridge method; returns a JSON-serializable result.</summary>
        public async Task<object> ExecuteAsync(
            string method,
            StringLookupArgs args,
            ITiaProjectFileHost host,
            ITiaCallContextSink context,
            CancellationToken cancellationToken)
        {
            var readerArguments = new Dictionary<string, string>(StringComparer.Ordinal);
            string operation;
            string exportTarget = null;
            string otherPath = null;
            switch (method)
            {
                case "projectfile.probe":
                    operation = "probe";
                    break;
                case "projectfile.read_state":
                    operation = "readState";
                    break;
                case "projectfile.structure":
                    operation = "structure";
                    Pass(readerArguments, "format", args.Get("format", null));
                    break;
                case "projectfile.content":
                    operation = "content";
                    Pass(readerArguments, "device", args.Get("device", null));
                    Pass(readerArguments, "block", args.Get("block", null));
                    Pass(readerArguments, "tagTable", args.Get("tagTable", null));
                    Pass(readerArguments, "dataType", args.Get("dataType", null));
                    Pass(readerArguments, "screen", args.Get("screen", null));
                    Pass(readerArguments, "includeKeys", args.Get("includeKeys", null));
                    Pass(readerArguments, "detail", args.Get("detail", null));
                    break;
                case "projectfile.xref":
                    operation = "xref";
                    Pass(readerArguments, "device", args.Get("device", null));
                    Pass(readerArguments, "nameFilter", args.Get("nameFilter", null));
                    Pass(readerArguments, "maxItems", args.Get("maxItems", null));
                    Pass(readerArguments, "cursor", args.Get("cursor", null));
                    break;
                case "projectfile.kinds":
                    operation = "kinds";
                    Pass(readerArguments, "device", args.Get("device", null));
                    break;
                case "projectfile.list":
                    operation = "list";
                    Pass(readerArguments, "objectKind", Required(args.Get("objectKind", null), "objectKind", "the object kind, e.g. faceplate, block, screen, discreteAlarm (TiaProjectFile(kinds) lists all)"));
                    Pass(readerArguments, "name", args.Get("name", null));
                    Pass(readerArguments, "device", args.Get("device", null));
                    Pass(readerArguments, "fields", args.Get("fields", null));
                    Pass(readerArguments, "maxItems", args.Get("maxItems", null));
                    Pass(readerArguments, "cursor", args.Get("cursor", null));
                    break;
                case "projectfile.get":
                    operation = "get";
                    Pass(readerArguments, "objectKind", Required(args.Get("objectKind", null), "objectKind", "the object kind, e.g. faceplate, block, screen, discreteAlarm (TiaProjectFile(kinds) lists all)"));
                    Pass(readerArguments, "name", Required(args.Get("name", null), "name", "one name, a JSON array of names or a wildcard (TiaProjectFile(list) shows the names)"));
                    Pass(readerArguments, "device", args.Get("device", null));
                    Pass(readerArguments, "detail", args.Get("detail", null));
                    Pass(readerArguments, "fields", args.Get("fields", null));
                    Pass(readerArguments, "include", args.Get("include", null));
                    Pass(readerArguments, "version", args.Get("version", null));
                    Pass(readerArguments, "maxItems", args.Get("maxItems", null));
                    Pass(readerArguments, "maxInstances", args.Get("maxInstances", null));
                    Pass(readerArguments, "includeKeys", args.Get("includeKeys", null));
                    Pass(readerArguments, "cursor", args.Get("cursor", null));
                    break;
                case "projectfile.search":
                    operation = "search";
                    Pass(readerArguments, "pattern", Required(args.Get("pattern", null), "pattern", "the text or regular expression to find"));
                    Pass(readerArguments, "regex", args.Get("regex", null));
                    Pass(readerArguments, "kinds", args.Get("kinds", null));
                    Pass(readerArguments, "device", args.Get("device", null));
                    Pass(readerArguments, "maxItems", args.Get("maxItems", null));
                    Pass(readerArguments, "cursor", args.Get("cursor", null));
                    break;
                case "projectfile.compare":
                    operation = "compare";
                    otherPath = Required(args.Get("otherPath", null), "otherPath", "the project folder, project file or archive to compare with");
                    Pass(readerArguments, "device", args.Get("device", null));
                    Pass(readerArguments, "block", args.Get("block", null));
                    Pass(readerArguments, "tagTable", args.Get("tagTable", null));
                    Pass(readerArguments, "dataType", args.Get("dataType", null));
                    Pass(readerArguments, "screen", args.Get("screen", null));
                    break;
                case "projectfile.program_info":
                    operation = "programInfo";
                    Pass(readerArguments, "device", args.Get("device", null));
                    break;
                case "projectfile.communication":
                    operation = "communication";
                    Pass(readerArguments, "device", args.Get("device", null));
                    Pass(readerArguments, "includeSymbols", args.Get("includeSymbols", null));
                    break;
                case "projectfile.sources":
                    operation = "sources";
                    Pass(readerArguments, "device", args.Get("device", null));
                    Pass(readerArguments, "name", args.Get("name", null));
                    Pass(readerArguments, "kinds", args.Get("kinds", null));
                    exportTarget = args.Get("targetPath", null);
                    break;
                case "projectfile.render":
                    operation = "render";
                    Pass(readerArguments, "objectKind", Required(args.Get("objectKind", null), "objectKind", "screen or faceplate"));
                    Pass(readerArguments, "name", Required(args.Get("name", null), "name", "one name, a JSON array of names or a wildcard (TiaProjectFile(list) shows the names)"));
                    Pass(readerArguments, "device", args.Get("device", null));
                    Pass(readerArguments, "version", args.Get("version", null));
                    Pass(readerArguments, "scale", args.Get("scale", null));
                    Pass(readerArguments, "language", args.Get("language", null));
                    Pass(readerArguments, "runtimeVisibility", args.Get("runtimeVisibility", null));
                    Pass(readerArguments, "inScreenWindow", args.Get("inScreenWindow", null));
                    Pass(readerArguments, "inline", args.Get("inline", null));
                    Pass(readerArguments, "elements", args.Get("elements", null));
                    Pass(readerArguments, "elementProperties", args.Get("elementProperties", null));
                    exportTarget = args.Get("targetPath", null) ?? TiaPlcOnlineOperations.DefaultFolder("render");
                    break;
                case "projectfile.simatic_ml":
                    operation = "simaticMl";
                    Pass(readerArguments, "block", args.Get("block", null));
                    Pass(readerArguments, "maxItems", args.Get("maxItems", null));
                    Pass(readerArguments, "cursor", args.Get("cursor", null));
                    break;
                case "projectfile.verify":
                    operation = "verify";
                    Pass(readerArguments, "format", args.Get("format", null));
                    break;
                default:
                    throw new TiaMcpException(McpErrorCodes.MethodNotFound, "Unknown method: " + method);
            }

            Pass(readerArguments, "allowUnknownVersion", args.Get("allowUnknownVersion", null));
            var timeout = ReadTimeout(args.Get("timeoutSeconds", null));
            var saveFirst = args.AsBool("saveFirst");

            var path = args.Get("path", null);
            if (string.IsNullOrWhiteSpace(path))
            {
                path = await host.TryGetBoundProjectPathAsync(cancellationToken).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(path))
                {
                    throw new ArgumentException(
                        "args.path is required: a project or library folder, its .apNN/.alNN file, a multiuser session (.amcNN/.alsNN), or a .zapNN/.zalNN archive "
                        + "(it can be left out only while this client is bound to a TIA Portal instance with exactly one open project).");
                }

                context?.RecordDefault("path", path);
            }

            var fullPath = TiaMcpPathGuard.EnsureFileOrDirectoryExists(path, "TIA project");
            var projectDirectory = ProjectDirectoryOf(fullPath);
            if (!string.IsNullOrWhiteSpace(exportTarget))
            {
                readerArguments["targetPath"] = TiaMcpPathGuard.EnsureOutputDirectoryOutside(exportTarget, SessionFolderOf(projectDirectory) ?? projectDirectory, "targetPath");
            }

            // An archive is a copy; only a project folder can be open in TIA Portal.
            var open = projectDirectory == null
                ? null
                : await host.FindOpenProjectAsync(projectDirectory, cancellationToken).ConfigureAwait(false);
            bool? saved = null;
            if (saveFirst)
            {
                saved = await SaveFirstAsync(open, host, context, cancellationToken).ConfigureAwait(false);
            }

            if (otherPath != null)
            {
                await AddOtherPathAsync(otherPath, fullPath, readerArguments, host, context, cancellationToken).ConfigureAwait(false);
            }

            var response = await _reader.InvokeAsync(operation, fullPath, readerArguments, timeout, cancellationToken).ConfigureAwait(false);
            return BuildResult(operation, fullPath, response, open, saved, context);
        }

        /// <summary>
        /// compare: checks the second path and tells when a TIA Portal instance has it open with unsaved changes
        /// (saveFirst saves the project of <c>path</c> only).
        /// </summary>
        private static async Task AddOtherPathAsync(
            string otherPath,
            string fullPath,
            IDictionary<string, string> readerArguments,
            ITiaProjectFileHost host,
            ITiaCallContextSink context,
            CancellationToken cancellationToken)
        {
            var otherFullPath = TiaMcpPathGuard.EnsureFileOrDirectoryExists(otherPath, "TIA project (otherPath)");
            readerArguments["otherPath"] = otherFullPath;
            var otherDirectory = ProjectDirectoryOf(otherFullPath);
            if (string.Equals(otherDirectory ?? otherFullPath, ProjectDirectoryOf(fullPath) ?? fullPath, StringComparison.OrdinalIgnoreCase))
            {
                context?.AddNotice("path and otherPath are the same project: the comparison shows no difference.");
                return;
            }

            var otherOpen = otherDirectory == null
                ? null
                : await host.FindOpenProjectAsync(otherDirectory, cancellationToken).ConfigureAwait(false);
            if (otherOpen != null && otherOpen.UnsavedChanges != false)
            {
                context?.AddNotice(
                    "TIA Portal process " + otherOpen.ProcessId + " has the project of otherPath open"
                    + (otherOpen.UnsavedChanges == true ? " with unsaved changes" : "; whether it has unsaved changes is not known")
                    + ". The comparison uses its saved state (saveFirst saves the project of path only; save the other one with TiaProject(save)).");
            }
        }

        /// <summary>
        /// saveFirst: saves the project in its TIA Portal instance when it has (or may have) unsaved changes. Returns true
        /// when it saved, false when nothing was to save.
        /// </summary>
        private static async Task<bool> SaveFirstAsync(
            TiaProjectFileOpenState open,
            ITiaProjectFileHost host,
            ITiaCallContextSink context,
            CancellationToken cancellationToken)
        {
            if (open == null)
            {
                context?.AddNotice("saveFirst had no effect: no TIA Portal instance has this project open, so the files hold its current state.");
                return false;
            }

            if (!open.SessionAttached)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotConnected,
                    "saveFirst needs a session with TIA Portal process " + open.ProcessId + ", which has the project open. Nothing was saved or read.",
                    "Call TiaInstance(attach) with processId " + open.ProcessId + " first, or leave saveFirst out to read the saved state.",
                    details: new { processId = open.ProcessId, projectPath = open.ProjectPath });
            }

            if (open.UnsavedChanges == false)
            {
                return false;
            }

            await host.SaveAsync(open, cancellationToken).ConfigureAwait(false);
            open.UnsavedChanges = false;
            open.Note = null;
            return true;
        }

        private static object BuildResult(
            string operation,
            string fullPath,
            OfflineReaderResponse response,
            TiaProjectFileOpenState open,
            bool? saved,
            ITiaCallContextSink context)
        {
            var result = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = fullPath };
            if (response.File.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in response.File.EnumerateObject())
                {
                    if (property.Name != "path")
                    {
                        result[property.Name] = property.Value;
                    }
                }
            }

            var loaded = response.ReadState.ValueKind == JsonValueKind.Object;
            result["readState"] = loaded ? (object)response.ReadState : null;

            // Without an instance that has the project open nothing can be unsaved; null means that it is not known.
            result["unsavedChanges"] = open == null ? false : open.UnsavedChanges;
            result["openInTia"] = open == null
                ? null
                : new
                {
                    processId = open.ProcessId,
                    version = open.Version,
                    sessionAttached = open.SessionAttached
                };
            if (saved.HasValue)
            {
                result["saved"] = saved.Value;
            }

            if (response.Data.ValueKind != JsonValueKind.Undefined && response.Data.ValueKind != JsonValueKind.Null)
            {
                result[operation] = response.Data;
            }

            result["reader"] = new
            {
                durationMs = response.ElapsedMs,
                cached = response.Cached,
                peakMemoryMb = response.PeakMemoryBytes <= 0 ? (long?)null : response.PeakMemoryBytes / (1024 * 1024)
            };

            AddNotices(operation, loaded ? response.ReadState : default(JsonElement), open, context);
            return result;
        }

        private static void AddNotices(string operation, JsonElement readState, TiaProjectFileOpenState open, ITiaCallContextSink context)
        {
            if (context == null)
            {
                return;
            }

            var savedUtc = readState.ValueKind == JsonValueKind.Object && readState.TryGetProperty("savedUtc", out var s) && s.ValueKind == JsonValueKind.String
                ? s.GetString()
                : null;
            if (open != null && open.UnsavedChanges == true)
            {
                context.AddNotice(
                    "TIA Portal process " + open.ProcessId + " has unsaved changes of this project. The result shows the state saved"
                    + (savedUtc == null ? string.Empty : " at " + savedUtc) + ", not the changes. Pass saveFirst true to save and read the current state.");
            }
            else if (open != null && open.UnsavedChanges == null)
            {
                context.AddNotice(
                    "TIA Portal process " + open.ProcessId + " has this project open; unsavedChanges is not known"
                    + (string.IsNullOrEmpty(open.Note) ? string.Empty : " (" + open.Note + ")")
                    + ". The result shows the saved state" + (savedUtc == null ? "." : " of " + savedUtc + "."));
            }

            if (readState.ValueKind != JsonValueKind.Object)
            {
                return;
            }

            if (readState.TryGetProperty("complete", out var complete) && complete.ValueKind == JsonValueKind.False)
            {
                context.AddNotice(
                    "TIA Portal was saving the project while it was read: readState.complete is false and the records of the save in "
                    + "progress were left out. Repeat the call for the new state.");
            }

            if ((operation == "xref" || operation == "programInfo")
                && readState.TryGetProperty("xrefCurrent", out var xrefCurrent) && xrefCurrent.ValueKind == JsonValueKind.False)
            {
                context.AddNotice(
                    "readState.xrefCurrent is false: XRef\\XRef.db does not belong to the save that was read, so cross references and "
                    + "the assignment list can be out of date. Compile the project in TIA Portal and save it, then repeat the call.");
            }
        }

        /// <summary>
        /// The project folder of a path: the folder itself, or the folder of a .apNN/.alNN/.amcNN file; for the folder or the
        /// .alsNN file of a multiuser session its subfolder LS, which the reader reads; null for an archive or another file.
        /// </summary>
        internal static string ProjectDirectoryOf(string fullPath)
        {
            string folder;
            if (Directory.Exists(fullPath))
            {
                folder = fullPath;
            }
            else if (TiaMcpPathGuard.LooksLikeTiaProjectFile(fullPath) || TiaMcpPathGuard.LooksLikeTiaLibraryFile(fullPath)
                || MultiuserFile.IsMatch(Path.GetExtension(fullPath) ?? string.Empty))
            {
                folder = Path.GetDirectoryName(fullPath);
            }
            else
            {
                return null;
            }

            var localSession = Path.Combine(folder, "LS");
            return !File.Exists(Path.Combine(folder, "System", "PEData.plf")) && HasSessionFile(folder)
                && File.Exists(Path.Combine(localSession, "System", "PEData.plf"))
                    ? localSession
                    : folder;
        }

        /// <summary>The multiuser session folder (with the .alsNN file) that a project folder LS or SV belongs to, or null.</summary>
        internal static string SessionFolderOf(string projectDirectory)
        {
            var parent = projectDirectory == null ? null : Path.GetDirectoryName(projectDirectory.TrimEnd('\\', '/'));
            return !string.IsNullOrEmpty(parent) && Directory.Exists(parent) && HasSessionFile(parent) ? parent : null;
        }

        private static bool HasSessionFile(string folder)
        {
            return Directory.EnumerateFiles(folder, "*.als*").Any(f => SessionFile.IsMatch(Path.GetExtension(f)));
        }

        private static readonly Regex MultiuserFile = new Regex(@"^\.(amc|als)\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex SessionFile = new Regex(@"^\.als\d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        internal static TimeSpan ReadTimeout(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return OfflineReaderClient.DefaultTimeout;
            }

            if (!int.TryParse(raw.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var seconds)
                || seconds < 1 || seconds > MaxTimeoutSeconds)
            {
                throw new ArgumentException("args.timeoutSeconds must be an integer from 1 to " + MaxTimeoutSeconds + ", not '" + raw.Trim() + "'.");
            }

            return TimeSpan.FromSeconds(seconds);
        }

        private static string Required(string value, string key, string what)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("args." + key + " is required: " + what + ".");
            }

            return value;
        }

        private static void Pass(IDictionary<string, string> target, string key, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                target[key] = value.Trim();
            }
        }

        /// <summary>Ends every running OfflineReader process (server stop).</summary>
        public void Dispose()
        {
            _reader.Dispose();
        }
    }
}
