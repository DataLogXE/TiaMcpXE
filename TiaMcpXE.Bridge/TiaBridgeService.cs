// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    public sealed partial class TiaBridgeService : ITiaMcpBridge, IDisposable
    {
        private readonly object _sync = new object();
        private readonly TiaOpennessStaThread _sta = new TiaOpennessStaThread();
        private TiaConnectionState _connectionState = TiaConnectionState.Disconnected;
        private string _activeDllPath;
        private object _tiaPortalInstance;
        private Assembly _opennessAssembly;
        private Type _tiaPortalType;
        private bool _ownedByBridge;
        private int? _attachedProcessId;
        private string _portalMode;
        private int? _cachedOpenProjectCount;
        private int _cachedRunningProcessCount;
        private IDisposable _opennessDialogWatcher;
        private TiaConnectOptions _connectOptions = new TiaConnectOptions();
        private readonly TiaOpennessConfirmationHandler _confirmationHandler = new TiaOpennessConfirmationHandler();
        private bool _disposed;

        /// <summary>Directory of the MCP diagnostic log (reported by status/info; set by the host).</summary>
        public string DiagnosticsLogDirectory { get; set; }

        /// <summary>Openness STA thread (tests block it to verify the STA-free fast path).</summary>
        internal TiaOpennessStaThread Sta => _sta;

        public event EventHandler<string> LogReceived;
        public event EventHandler<TiaConnectionState> ConnectionStateChanged;

        public TiaConnectionState ConnectionState
        {
            get
            {
                lock (_sync)
                {
                    return _connectionState;
                }
            }
        }

        public string ActiveDllPath
        {
            get
            {
                lock (_sync)
                {
                    return _activeDllPath;
                }
            }
        }

        public bool IsBridgeReady
        {
            get
            {
                lock (_sync)
                {
                    return _opennessAssembly != null && _tiaPortalType != null;
                }
            }
        }

        public bool IsPortalConnected
        {
            get
            {
                lock (_sync)
                {
                    return _tiaPortalInstance != null;
                }
            }
        }

        public int? AttachedProcessId
        {
            get
            {
                lock (_sync)
                {
                    return _attachedProcessId;
                }
            }
        }

        public bool IsPortalOwnedByBridge
        {
            get
            {
                lock (_sync)
                {
                    return _ownedByBridge;
                }
            }
        }

        public string PortalMode
        {
            get
            {
                lock (_sync)
                {
                    return _portalMode;
                }
            }
        }

        /// <summary>Connects to TIA; work runs on a dedicated STA thread for COM (also used from TCP host).</summary>
        public Task ConnectAsync(string opennessDllPath, TiaConnectOptions options = null)
        {
            options = options ?? TiaConnectOptions.FromEnvironmentOrDefault();
            return _sta.RunAsync(
                () =>
            {
                ConnectCore(opennessDllPath, options);
                return 0;
            });
        }

        public Task<object> ExecuteMcpInstanceMethodAsync(string method, IDictionary<string, string> arguments = null)
        {
            return ExecuteMcpInstanceMethodAsync(method, arguments, CancellationToken.None);
        }

        /// <summary>
        /// Runs a bridge MCP method on the Openness STA thread and materializes the result into JSON-safe values
        /// before returning (see <see cref="TiaBridgeResultMaterializer"/>). Bridge methods must not leak COM/Openness
        /// references in their return objects.
        /// </summary>
        public Task<object> ExecuteMcpInstanceMethodAsync(string method, IDictionary<string, string> arguments, CancellationToken cancellationToken)
        {
            return ExecuteMcpInstanceMethodAsync(method, arguments, cancellationToken, null);
        }

        /// <summary>
        /// Same as <see cref="ExecuteMcpInstanceMethodAsync(string, IDictionary{string, string}, CancellationToken)"/>;
        /// methods that never touch Openness (ping, status, info while the STA is busy) are answered immediately
        /// without queueing behind running Openness work.
        /// </summary>
        public Task<object> ExecuteMcpInstanceMethodAsync(
            string method,
            IDictionary<string, string> arguments,
            CancellationToken cancellationToken,
            ITiaCallObserver observer)
        {
            var normalizedMethod = (method ?? string.Empty).Trim().ToLowerInvariant();
            if (IsStaFreeMethod(normalizedMethod))
            {
                observer?.OnStarted();
                try
                {
                    return Task.FromResult(
                        TiaBridgeResultMaterializer.Materialize(ExecuteWithoutSta(normalizedMethod, new StringLookupArgs(arguments))));
                }
                catch (Exception ex)
                {
                    return Task.FromException<object>(ex);
                }
                finally
                {
                    observer?.OnCompleted();
                }
            }

            return _sta.RunAsync(
                () =>
            {
                MarkMcpActivity();
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var ok = false;
                try
                {
                    // Dialog events are subscribed only for the duration of the call (see TiaOpennessConfirmationHandler).
                    _confirmationHandler.BeginCall();
                    // Read-only calls let queued reads run between the items of their bulk loops.
                    var runQueuedReads = (observer as ITiaCallControl)?.IsReadOnly == true
                        ? () => _sta.RunQueuedReadOnlyCalls()
                        : (Action)null;
                    using (TiaMcpCallContext.Enter(observer as ITiaCallContextSink, cancellationToken, _attachedProcessId, runQueuedReads))
                    {
                        var result = TiaBridgeResultMaterializer.Materialize(ExecuteInstanceMethodCore(method, arguments));
                        WarnWhenMainSafetyBlockLost(normalizedMethod, arguments);
                        NoteMultiuserWrite(normalizedMethod, arguments, (observer as ITiaCallControl)?.IsReadOnly);
                        ok = true;
                        return result;
                    }
                }
                finally
                {
                    _confirmationHandler.EndCall();
                    MarkMcpActivity();
                    RecordStatusAfterCall(normalizedMethod, watch.ElapsedMilliseconds, ok);
                }
            },
                cancellationToken,
                observer,
                normalizedMethod);
        }

        public Task DisconnectAsync()
        {
            return _sta.RunAsync(
                () =>
            {
                DisconnectCore();
                return 0;
            });
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            try
            {
                _sta.RunAsync(
                    () =>
                {
                    DisconnectCore();
                    return 0;
                }).GetAwaiter().GetResult();
            }
            catch
            {
                // ignored
            }

            StopMonitoring();
            _sta.Dispose();
        }

        private void ConnectCore(string opennessDllPath, TiaConnectOptions options)
        {
            if (string.IsNullOrWhiteSpace(opennessDllPath))
            {
                throw new ArgumentException("A valid Openness DLL path is required.", nameof(opennessDllPath));
            }

            if (!File.Exists(opennessDllPath))
            {
                throw new FileNotFoundException("Siemens.Engineering.dll was not found.", opennessDllPath);
            }

            if (IsBridgeReady)
            {
                WriteLog("Bridge init request ignored: Openness already loaded.");
                return;
            }

            SetState(TiaConnectionState.Connecting);
            WriteLog("Loading Openness assembly...");
            _connectOptions = options ?? TiaConnectOptions.FromEnvironmentOrDefault();
            StartOrReplaceOpennessDialogWatcher(_connectOptions);
            try
            {
                // TIA V21+: often Siemens.Engineering.Base.dll under PublicAPI\Vxx\net48\ (Siemens docs).
                // Registering first binds every satellite lookup (WinCC Unified, Safety) to this version's folder and
                // refuses a second Openness version in the same process.
                var installation = TiaOpennessInstallPaths.RegisterLoadedEntryAssembly(opennessDllPath);
                _opennessAssembly = Assembly.LoadFrom(opennessDllPath);
                WriteLog("Openness " + installation.VersionLabel + " loaded from " + installation.OpennessDirectory + ".");
                _tiaPortalType = _opennessAssembly.GetType("Siemens.Engineering.TiaPortal", true);
                lock (_sync)
                {
                    _activeDllPath = opennessDllPath;
                    _ownedByBridge = false;
                    _attachedProcessId = null;
                    _portalMode = null;
                }

                SetState(TiaConnectionState.Connected);
                WriteLog("Bridge ready: Openness loaded. No TIA session attached yet.");
                var opennessGroup = TiaOpennessGroup.ForCurrentProcess;
                if (opennessGroup.IsMember == false)
                {
                    WriteLog("Warning: " + opennessGroup.Guidance);
                }

                StartMonitoring();
            }
            catch (Exception ex)
            {
                StopOpennessDialogWatcher();
                SetState(TiaConnectionState.Error);
                WriteLog("Connection failed: " + ex.Message);
                throw;
            }
        }

        /// <summary>Bulk export results with summaryOnly: only skipped or failed items are listed.</summary>
        private static object WithSummaryOnly(StringLookupArgs args, object result)
        {
            return args.AsBool("summaryOnly", false)
                ? TiaBridgeResultMaterializer.OmitSucceededItems(TiaBridgeResultMaterializer.Materialize(result))
                : result;
        }

        /// <summary>
        /// Writes of TiaPlcSoftware with expectedContentHash: checks the hashes in the same STA call before the write (no other
        /// MCP call can run in between) and returns the new hashes as contentHashes.
        /// </summary>
        private object ExecuteWithContentHashGuard(string normalizedMethod, StringLookupArgs args)
        {
            var raw = args.Get("expectedContentHash", null);
            var objectKind = string.IsNullOrWhiteSpace(raw) ? null : TiaOpennessPlcSoftwareOperations.ContentHashKindOfMethod(normalizedMethod);
            if (objectKind == null)
            {
                return ExecuteInstanceMethodCoreInner(normalizedMethod, args);
            }

            EnsurePortalConnected();
            var expected = TiaOpennessPlcSoftwareOperations.ParseExpectedContentHashes(raw, args.Get("name", null), normalizedMethod);
            var project = args.Get("path", null);
            var device = args.Get("device", null);
            var groupPath = args.Get("groupPath", null);
            TiaOpennessPlcSoftwareOperations.CheckExpectedContentHashes(
                _tiaPortalInstance, _tiaPortalType, project, device, objectKind, groupPath, expected, normalizedMethod);
            var result = TiaBridgeResultMaterializer.Materialize(ExecuteInstanceMethodCoreInner(normalizedMethod, args));
            var after = TiaOpennessPlcSoftwareOperations.ComputeContentHashes(
                _tiaPortalInstance, _tiaPortalType, project, device, objectKind, groupPath, expected.Keys, normalizedMethod);
            return TiaBridgeResultMaterializer.WithField(result, "contentHashes", after);
        }

        private object ExecuteInstanceMethodCore(string method, IDictionary<string, string> arguments)
        {
            var normalizedMethod = (method ?? string.Empty).Trim().ToLowerInvariant();
            var args = new StringLookupArgs(arguments);
            WriteLog("MCP method received: " + normalizedMethod);
            TiaFileVersionGuard.ThrowIfNewer(normalizedMethod, args);

            var dialogActive = IsDialogTriggeringMethod(normalizedMethod);
            if (dialogActive)
            {
                NotifyOpennessDialogActivityStart();
            }

            try
            {
                using (TiaOpennessPlcSoftwareOperations.EnterUnitScope(normalizedMethod, args.Get("unit", null)))
                {
                    return ExecuteWithContentHashGuard(normalizedMethod, args);
                }
            }
            catch (Exception ex) when (LogUnexpectedError(normalizedMethod, ex))
            {
                throw;
            }
            catch (Exception ex) when (_tiaPortalInstance != null
                && (TiaOpennessExceptionClassifier.IsSessionLoss(ex) || HasAttachedProcessExited()))
            {
                var inner = TiaOpennessExceptionClassifier.Unwrap(ex);
                ResetLostSession(inner.GetType().Name + ": " + inner.Message);
                throw new TiaMcpException(
                    McpErrorCodes.SessionLost,
                    "The TIA Portal session was lost during " + normalizedMethod + ": " + inner.Message,
                    null,
                    ex);
            }
            finally
            {
                if (dialogActive)
                {
                    NotifyOpennessDialogActivityEnd();
                }
            }
        }

        /// <summary>
        /// Exception filter that never catches: writes an operating system error with its stack trace to the log. Its
        /// message alone ("Access is denied") does not tell which step failed.
        /// </summary>
        private bool LogUnexpectedError(string method, Exception ex)
        {
            var inner = TiaOpennessExceptionClassifier.Unwrap(ex);
            if (inner is System.ComponentModel.Win32Exception)
            {
                WriteLog("Unexpected error in " + method + ": " + inner);
            }

            return false;
        }

        /// <summary>
        /// Methods answered off the STA thread: they read only cached bridge state, so they never wait behind
        /// a long Openness call. <c>tia.instance.info</c> is live on an idle STA and a snapshot while it is busy.
        /// </summary>
        private bool IsStaFreeMethod(string normalizedMethod)
        {
            return normalizedMethod == "server.ping"
                || normalizedMethod == "server.status"
                || (normalizedMethod == "tia.instance.info" && !_sta.IsIdle);
        }

        /// <summary>
        /// documentWrite source: the source text, or the content of sourceFile (.s7dcl) for long blocks; a .s7res file of
        /// the same name next to it is returned as <paramref name="resources"/>.
        /// </summary>
        private static string ReadSdSourceArg(StringLookupArgs args, out string resources)
        {
            resources = null;
            var source = args.Get("source", null);
            var sourceFile = args.Get("sourceFile", null);
            if (!string.IsNullOrWhiteSpace(source))
            {
                if (!string.IsNullOrWhiteSpace(sourceFile))
                {
                    throw new ArgumentException("Pass either source or sourceFile, not both.");
                }

                return source;
            }

            if (string.IsNullOrWhiteSpace(sourceFile))
            {
                throw new ArgumentException("source (SIMATIC SD text) or sourceFile (path of a .s7dcl file) is required.");
            }

            var full = TiaMcpPathGuard.EnsureFileExists(sourceFile, "SIMATIC SD source");
            var resourceFile = Path.ChangeExtension(full, ".s7res");
            if (File.Exists(resourceFile))
            {
                resources = File.ReadAllText(resourceFile);
            }

            return File.ReadAllText(full);
        }

        /// <summary>
        /// One WinCC Unified screen item operation for the item in name, or for every item that names (list), a wildcard
        /// in name, itemType or containedType select.
        /// </summary>
        private object RunOnScreenItems(StringLookupArgs args, string normalizedMethod, Func<string, object> single, bool dryRun = false)
        {
            return TiaOpennessHmiUnifiedOperations.RunOnScreenItems(
                _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                args.Get("screenName", null), args.Get("name", null), args.Get("names", null),
                args.Get("itemType", null), args.Get("containedType", null), normalizedMethod, single, dryRun);
        }

        private object ExecuteWithoutSta(string normalizedMethod, StringLookupArgs args)
        {
            if (normalizedMethod == "server.ping")
            {
                return new { message = "pong" };
            }

            if (normalizedMethod == "server.status")
            {
                return BuildInstanceInfo(live: false);
            }

            if (normalizedMethod == "tia.instance.info")
            {
                return BuildInstanceInfo(live: false);
            }

            throw new InvalidOperationException("Method is not STA-free: " + normalizedMethod);
        }

        private object ExecuteInstanceMethodCoreInner(string normalizedMethod, StringLookupArgs args)
        {
            if (normalizedMethod == "tia.version.info")
            {
                EnsureBridgeReady();
                var version = _opennessAssembly.GetName().Version;
                return new
                {
                    assemblyVersion = version?.ToString(),
                    tiaVersion = TiaOpennessInstallPaths.LoadedInstallation?.VersionLabel,
                    activeDll = ActiveDllPath,
                    bridgeReady = IsBridgeReady,
                    sessionConnected = IsPortalConnected,
                    portalMode = PortalMode
                };
            }

            if (normalizedMethod == "tia.project.list")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectOperations.ListOpenProjects(_opennessAssembly, _tiaPortalInstance, _tiaPortalType);
            }

            if (normalizedMethod == "tia.project.open")
            {
                EnsurePortalConnected();
                TiaMcpPathGuard.EnsureFileExists(args.Get("path", null), "project");
                return TiaOpennessProjectOperations.OpenProject(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.AsBool("upgrade"),
                    args.Get("user", null),
                    args.Get("password", null),
                    args.Get("userType", null));
            }

            if (normalizedMethod == "tia.project.create")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectOperations.CreateProject(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("directory", null),
                    args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.portal_settings.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPortalSettingsOperations.GetSettings(_tiaPortalInstance, args.Get("folder", null));
            }

            if (normalizedMethod == "tia.project.portal_settings.set")
            {
                EnsurePortalConnected();
                return TiaOpennessPortalSettingsOperations.SetSetting(
                    _tiaPortalInstance,
                    args.Get("folder", null),
                    args.Get("setting", null),
                    args.Get("value", null));
            }

            if (normalizedMethod == "tia.project.language.get")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLanguageOperations.GetProjectLanguages(_tiaPortalInstance, _tiaPortalType, args.Get("path", null));
            }

            if (normalizedMethod == "tia.project.language.set")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLanguageOperations.SetProjectLanguages(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("add", null), args.Get("remove", null),
                    args.Get("editingLanguage", null), args.Get("referenceLanguage", null));
            }

            if (normalizedMethod == "tia.project.graphic.list")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectGraphicsOperations.ListGraphics(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.graphic.export")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectGraphicsOperations.ExportGraphics(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("name", null),
                    args.Get("exportDir", null), args.Get("exportMode", null));
            }

            if (normalizedMethod == "tia.project.graphic.import")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectGraphicsOperations.ImportGraphic(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("sourcePath", null),
                    args.Get("name", null), args.Get("importMode", null));
            }

            if (normalizedMethod == "tia.project.graphic.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectGraphicsOperations.DeleteGraphic(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.texts.export")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLanguageOperations.ExportProjectTexts(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("targetPath", null),
                    args.Get("sourceLanguage", null), args.Get("targetLanguage", null), args.AsBool("overwrite", false));
            }

            if (normalizedMethod == "tia.project.texts.import")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLanguageOperations.ImportProjectTexts(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("sourcePath", null),
                    args.AsBool("updateSourceLanguage", false));
            }

            if (normalizedMethod == "tia.project.save")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectOperations.SaveProject(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null));
            }

            if (normalizedMethod == "tia.project.close")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectOperations.CloseProject(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.AsBool("save", false),
                    args.AsBool("discardChanges", false));
            }

            if (normalizedMethod == "tia.project.compile")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectOperations.CompileProject(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null));
            }

            if (normalizedMethod == "tia.project.archive")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectOperations.ArchiveProject(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("archivePath", null),
                    args.AsBool("overwrite", false),
                    args.AsBool("save", false));
            }

            if (normalizedMethod == "tia.project.retrieve")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectOperations.RetrieveProject(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("archivePath", null),
                    args.Get("targetDirectory", null),
                    args.Get("name", null),
                    args.Get("user", null),
                    args.Get("password", null),
                    args.Get("userType", null));
            }

            if (normalizedMethod == "tia.library.list")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryOperations.ListOpenGlobalLibraries(
                    _tiaPortalInstance,
                    _tiaPortalType);
            }

            if (normalizedMethod == "tia.library.open")
            {
                EnsurePortalConnected();
                TiaMcpPathGuard.EnsureFileExists(args.Get("path", null), "global library");
                return TiaOpennessGlobalLibraryOperations.OpenGlobalLibrary(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.AsBool("upgrade"),
                    args.Get("openMode", null) ?? args.Get("mode", null));
            }

            if (normalizedMethod == "tia.library.create")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryOperations.CreateGlobalLibrary(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("directory", null),
                    args.Get("name", null),
                    args.Get("author", null),
                    args.Get("comment", null));
            }

            if (normalizedMethod == "tia.library.save")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryOperations.SaveGlobalLibrary(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true));
            }

            if (normalizedMethod == "tia.library.close")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryOperations.CloseGlobalLibrary(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true));
            }

            if (normalizedMethod == "tia.library.archive")
            {
                EnsurePortalConnected();
                var targetDir = args.Get("archiveDirectory", null) ?? args.Get("archivePath", null);
                return TiaOpennessGlobalLibraryOperations.ArchiveGlobalLibrary(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true),
                    targetDir,
                    args.Get("archiveName", null) ?? args.Get("fileName", null) ?? args.Get("archiveFileName", null),
                    args.Get("archivationMode", null) ?? args.Get("archivation", null) ?? args.Get("mode", null));
            }

            if (normalizedMethod == "tia.library.retrieve")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryOperations.RetrieveGlobalLibrary(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("archivePath", null),
                    args.Get("targetDirectory", null),
                    args.Get("openMode", null) ?? args.Get("mode", null),
                    args.AsBool("upgrade") || string.Equals(
                        args.Get("retrieveWithUpgrade", null) ?? "false",
                        "true",
                        StringComparison.OrdinalIgnoreCase));
            }

            if (normalizedMethod == "tia.library.get")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryContentOperations.GetOpenGlobalLibrary(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true));
            }

            if (normalizedMethod == "tia.library.folders.list")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryContentOperations.ListGlobalLibraryFolders(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true),
                    args.Get("root", null) ?? "both");
            }

            if (normalizedMethod == "tia.library.languages.list")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryContentOperations.ListGlobalLibraryLanguages(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true));
            }

            if (normalizedMethod == "tia.library.types.list")
            {
                EnsurePortalConnected();
                var cap = 2000;
                if (int.TryParse(
                    (args.Get("maxItems", null) ?? "2000").Trim(),
                    System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var parsed)
                    && parsed > 0)
                {
                    cap = parsed;
                }

                return TiaOpennessGlobalLibraryContentOperations.ListGlobalLibraryTypes(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true),
                    args.Get("folderPath", null) ?? args.Get("folder", null),
                    cap);
            }

            if (normalizedMethod == "tia.library.type.get")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryContentOperations.GetGlobalLibraryType(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true),
                    args.Get("typeName", null) ?? args.Get("name", null),
                    args.Get("typeGuid", null) ?? args.Get("guid", null));
            }

            if (normalizedMethod == "tia.library.type.versions.list")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryContentOperations.ListGlobalLibraryTypeVersions(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true),
                    args.Get("typeName", null) ?? args.Get("name", null),
                    args.Get("typeGuid", null) ?? args.Get("guid", null));
            }

            if (normalizedMethod == "tia.library.type.version.get")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryContentOperations.GetGlobalLibraryTypeVersion(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true),
                    args.Get("typeName", null) ?? args.Get("name", null),
                    args.Get("typeGuid", null) ?? args.Get("guid", null),
                    args.Get("version", null),
                    args.Get("versionIndex", null) ?? args.Get("index", null));
            }

            if (normalizedMethod == "tia.library.type.base")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryContentOperations.GetGlobalLibraryTypeBase(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true),
                    args.Get("typeName", null) ?? args.Get("name", null),
                    args.Get("typeGuid", null) ?? args.Get("guid", null),
                    args.Get("version", null));
            }

            if (normalizedMethod == "tia.library.master_copies.list")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryContentOperations.ListGlobalLibraryMasterCopies(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true),
                    args.Get("filter", null) ?? args.Get("q", null));
            }

            if (normalizedMethod == "tia.library.type.export")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryContentOperations.ExportGlobalLibraryTypeVersion(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true),
                    args.Get("targetPath", null) ?? args.Get("exportPath", null),
                    args.Get("typeName", null) ?? args.Get("name", null),
                    args.Get("typeGuid", null) ?? args.Get("guid", null),
                    args.Get("version", null),
                    args.Get("exportMode", null) ?? args.Get("mode", null));
            }

            if (normalizedMethod == "tia.library.type.create_from_document")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryContentOperations.CreateGlobalLibraryTypeFromDocument(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true),
                    args.Get("documentDirectory", null) ?? args.Get("sourceDirectory", null),
                    args.Get("fileNameWithoutExtension", null) ?? args.Get("fileName", null),
                    args.Get("importOptions", null),
                    args.Get("addVersionTypeName", null) ?? args.Get("addVersionToType", null),
                    args.Get("createOptions", null));
            }

            if (normalizedMethod == "tia.library.master_copy.instantiate")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryContentOperations.InstantiateGlobalLibraryMasterCopyInProject(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true),
                    args.Get("path", null) ?? args.Get("projectPath", null),
                    args.Get("masterCopyName", null) ?? args.Get("name", null),
                    args.Get("targetFolder", null) ?? args.Get("targetFolderPath", null));
            }

            if (normalizedMethod == "tia.library.master_copy.create_from_device")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryContentOperations.CreateGlobalLibraryMasterCopyFromProjectDevice(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true),
                    args.Get("path", null) ?? args.Get("projectPath", null),
                    args.Get("device", null),
                    args.Get("targetFolder", null) ?? args.Get("targetFolderPath", null) ?? args.Get("masterCopyFolderPath", null),
                    args.Get("newName", null) ?? args.Get("newMasterCopyName", null));
            }

            if (normalizedMethod == "tia.library.master_copy.create")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.CreateMasterCopyFromPlcObject(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("sourceKind", null) ?? "PlcCodeBlock",
                    args.Get("blockName", null),
                    args.Get("targetFolder", null),
                    TiaOpennessGlobalLibraryOperations.ResolveOpenGlobalLibrary(
                        _tiaPortalInstance, _tiaPortalType, ResolveGlobalLibraryKey(args, required: true), out _));
            }

            if (normalizedMethod == "tia.library.update_project")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.UpdateProjectFromLibrary(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("allTypesInLibrary", null),
                    args.Get("typeNameList", null),
                    args.Get("devices", null),
                    null,
                    TiaOpennessGlobalLibraryOperations.ResolveOpenGlobalLibrary(
                        _tiaPortalInstance, _tiaPortalType, ResolveGlobalLibraryKey(args, required: true), out _));
            }

            if (normalizedMethod == "tia.library.master_copy.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryContentOperations.DeleteGlobalLibraryMasterCopy(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true),
                    args.Get("masterCopyName", null) ?? args.Get("name", null),
                    args.Get("targetFolder", null) ?? args.Get("targetFolderPath", null) ?? args.Get("masterCopyFolderPath", null));
            }

            if (normalizedMethod == "tia.library.cleanup")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryContentOperations.CleanUpGlobalLibrary(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true),
                    args.Get("allTypes", null));
            }

            if (normalizedMethod == "tia.library.harmonize")
            {
                EnsurePortalConnected();
                return TiaOpennessGlobalLibraryContentOperations.HarmonizeOpenGlobalLibrary(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true),
                    args.Get("path", null),
                    args.Get("harmonizeMode", null) ?? args.Get("mode", null),
                    args.Get("allTypesInLibrary", null),
                    args.Get("typeNameList", null) ?? args.Get("typeNames", null));
            }

            if (normalizedMethod == "tia.library.update")
            {
                EnsurePortalConnected();
                return TiaOpennessLibraryUpdateOperations.UpdateLibraryBetween(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("sourceScope", null) ?? "project",
                    args.Get("sourceLibrary", null) ?? args.Get("sourceGlobalLibrary", null),
                    args.Get("sourcePath", null) ?? args.Get("path", null),
                    args.Get("targetScope", null) ?? "project",
                    args.Get("targetLibrary", null) ?? args.Get("targetGlobalLibrary", null),
                    args.Get("targetPath", null) ?? args.Get("path", null),
                    args.Get("allTypesInLibrary", null),
                    args.Get("typeNameList", null) ?? args.Get("typeNames", null),
                    args.Get("forceUpdateMode", null) ?? args.Get("force", null),
                    args.Get("deleteUnusedVersionsMode", null) ?? args.Get("deleteUnused", null),
                    args.Get("structureConflictResolutionMode", null) ?? args.Get("structure", null));
            }

            if (normalizedMethod == "tia.library.compare")
            {
                EnsurePortalConnected();
                return TiaOpennessLibraryCompareOperations.CompareGlobalLibraryToProjectLibrary(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    ResolveGlobalLibraryKey(args, required: true),
                    args.Get("path", null),
                    args.AsBool("includeIdentical"),
                    args.AsInt("maxItems") ?? 500);
            }

            if (normalizedMethod == "tia.project.library.get")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.GetProjectLibrarySummary(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null));
            }

            if (normalizedMethod == "tia.project.library.harmonize")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.HarmonizeProjectLibrary(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("harmonizeMode", null) ?? args.Get("mode", null),
                    args.Get("allTypesInLibrary", null),
                    args.Get("typeNameList", null) ?? args.Get("typeNames", null));
            }

            if (normalizedMethod == "tia.project.library.master_copy.create")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.CreateMasterCopyFromPlcObject(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("sourceKind", null) ?? "PlcCodeBlock",
                    args.Get("blockName", null) ?? args.Get("name", null),
                    args.Get("masterCopyFolderPath", null) ?? args.Get("folderPath", null));
            }

            if (normalizedMethod == "tia.project.library.type.create_from_document")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.CreateProjectLibraryTypeFromDocument(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("documentDirectory", null) ?? args.Get("sourceDirectory", null),
                    args.Get("fileNameWithoutExtension", null) ?? args.Get("fileName", null) ?? args.Get("name", null),
                    args.Get("importOptions", null),
                    args.Get("addVersionTypeName", null) ?? args.Get("addVersionToType", null),
                    args.Get("createOptions", null),
                    args.Get("device", null),
                    args.Get("folderPath", null),
                    args.Get("replaceExisting", null));
            }

            if (normalizedMethod == "tia.project.library.type.create_from_block")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.CreateProjectLibraryTypeFromBlock(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("blockName", null),
                    args.Get("sourceKind", null),
                    args.Get("folderPath", null),
                    args.Get("release", null),
                    args.Get("versionNumber", null),
                    args.Get("comment", null));
            }

            if (normalizedMethod == "tia.project.library.type.create_from_version")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.CreateProjectLibraryTypeFromVersion(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("typeName", null) ?? args.Get("name", null),
                    args.Get("typeGuid", null) ?? args.Get("guid", null),
                    args.Get("version", null) ?? args.Get("versionIndex", null) ?? args.Get("index", null),
                    args.Get("newTypeName", null) ?? args.Get("targetTypeName", null),
                    args.Get("sourceTypeName", null),
                    args.Get("sourceTypeGuid", null),
                    args.Get("sourceVersion", null),
                    args.Get("sourceScope", null) ?? args.Get("source", null),
                    args.Get("globalLibrary", null) ?? args.Get("sourceLibrary", null));
            }

            if (normalizedMethod == "tia.project.library.type.export")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.ExportProjectLibraryTypeVersion(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("targetPath", null) ?? args.Get("exportPath", null),
                    args.Get("typeName", null) ?? args.Get("name", null),
                    args.Get("typeGuid", null) ?? args.Get("guid", null),
                    args.Get("version", null) ?? args.Get("versionIndex", null) ?? args.Get("index", null),
                    args.Get("exportMode", null) ?? args.Get("mode", null));
            }

            if (normalizedMethod == "tia.project.library.master_copy.instantiate")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.InstantiateProjectLibraryMasterCopyInProject(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("masterCopyName", null) ?? args.Get("name", null),
                    args.Get("targetFolder", null) ?? args.Get("masterCopyFolderPath", null),
                    args.Get("targetKind", null),
                    args.Get("device", null),
                    args.Get("newName", null) ?? args.Get("newBlockName", null),
                    args.Get("targetGroup", null) ?? args.Get("groupPath", null) ?? args.Get("deviceGroup", null),
                    args.Get("parentDevice", null) ?? args.Get("hostDevice", null) ?? args.Get("parent", null));
            }

            if (normalizedMethod == "tia.project.library.master_copies.list")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.ListProjectLibraryMasterCopies(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("filter", null) ?? args.Get("q", null));
            }

            if (normalizedMethod == "tia.project.library.master_copy.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.DeleteProjectLibraryMasterCopy(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("masterCopyName", null) ?? args.Get("name", null),
                    args.Get("targetFolder", null) ?? args.Get("masterCopyFolderPath", null));
            }

            if (normalizedMethod == "tia.project.library.cleanup")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.CleanupProjectLibrary(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("cleanupMode", null) ?? args.Get("mode", null),
                    args.Get("allUnderTypeFolder", null) ?? args.Get("allTypes", null),
                    args.Get("typeGuids", null) ?? args.Get("guids", null));
            }

            if (normalizedMethod == "tia.project.library.types.list")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.ListProjectLibraryTypes(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.library.type.version.release")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.ReleaseProjectLibraryTypeVersion(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("typeName", null),
                    args.Get("typeGuid", null),
                    args.Get("versionNumber", null),
                    args.Get("author", null),
                    args.Get("comment", null),
                    args.Get("dependencies", null));
            }

            if (normalizedMethod == "tia.project.library.type.version.discard")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.DiscardProjectLibraryTypeVersion(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("typeName", null), args.Get("typeGuid", null));
            }

            if (normalizedMethod == "tia.project.library.type.version.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.DeleteProjectLibraryTypeVersion(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("typeName", null), args.Get("typeGuid", null),
                    args.Get("version", null));
            }

            if (normalizedMethod == "tia.project.library.update_project")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.UpdateProjectFromLibrary(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("allTypesInLibrary", null),
                    args.Get("typeNameList", null), args.Get("devices", null), args.Get("deleteUnusedVersions", null));
            }

            if (normalizedMethod == "tia.project.library.folder.create")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.CreateProjectLibraryFolder(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("folderKind", null), args.Get("folderPath", null));
            }

            if (normalizedMethod == "tia.project.library.folder.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.DeleteProjectLibraryFolder(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("folderKind", null), args.Get("folderPath", null));
            }

            if (normalizedMethod == "tia.project.library.master_copy.move")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.MoveProjectLibraryMasterCopy(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("masterCopyName", null),
                    args.Get("sourceFolder", null), args.Get("targetFolder", null));
            }

            if (normalizedMethod == "tia.project.library.type.set")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.SetProjectLibraryTypeFlags(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("typeName", null), args.Get("typeGuid", null),
                    args.Get("doNotUse", null));
            }

            if (normalizedMethod == "tia.project.library.type.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.DeleteProjectLibraryType(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("typeName", null), args.Get("typeGuid", null));
            }

            if (normalizedMethod == "tia.project.library.type.version.edit")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.EditProjectLibraryTypeVersion(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("typeName", null),
                    args.Get("typeGuid", null),
                    args.Get("version", null),
                    args.Get("device", null),
                    args.Get("scopeKind", null));
            }

            if (normalizedMethod == "tia.project.library.type.version.set_default")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.SetDefaultProjectLibraryTypeVersion(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("typeName", null),
                    args.Get("typeGuid", null),
                    args.Get("version", null));
            }

            if (normalizedMethod == "tia.project.library.instances.list")
            {
                EnsurePortalConnected();
                return TiaOpennessProjectLibraryOperations.ListTypeVersionInstances(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("typeName", null) ?? args.Get("name", null),
                    args.Get("typeGuid", null) ?? args.Get("guid", null),
                    args.Get("version", null) ?? args.Get("versionIndex", null) ?? args.Get("index", null),
                    args.Get("device", null),
                    args.Get("scopeKind", null) ?? "PlcSoftware");
            }

            if (normalizedMethod == "tia.project.plc.block.list")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ListPlcBlocks(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("groupPath", null) ?? args.Get("group", null),
                    args.Get("nameFilter", null) ?? args.Get("filter", null),
                    args.AsBool("includeSystemBlocks", false));
            }

            if (normalizedMethod == "tia.project.plc.block.export")
            {
                EnsurePortalConnected();
                return WithSummaryOnly(args, TiaOpennessPlcSoftwareOperations.ExportPlcBlock(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null) ?? args.Get("blockName", null),
                    args.Get("names", null),
                    args.Get("groupPath", null) ?? args.Get("group", null),
                    args.Get("nameFilter", null),
                    args.AsBool("recursive", true),
                    args.Get("targetPath", null) ?? args.Get("exportPath", null),
                    args.AsBool("overwrite", true),
                    args.Get("exportMode", null) ?? args.Get("mode", null)));
            }

            if (normalizedMethod == "tia.project.plc.block.editor.open")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ShowPlcObjectInEditor(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "block",
                    args.Get("name", null),
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.editor.open")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ShowPlcObjectInEditor(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "tagTable",
                    args.Get("name", null),
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.type.editor.open")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ShowPlcObjectInEditor(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "type",
                    args.Get("name", null),
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.device.editor.open")
            {
                EnsurePortalConnected();
                return TiaOpennessDeviceOperations.ShowDevicesAndNetworksEditor(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("view", null));
            }

            if (normalizedMethod == "tia.project.plc.block.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetPlcObject(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "block",
                    args.Get("name", null),
                    args.Get("names", null),
                    args.Get("groupPath", null),
                    args.Get("nameFilter", null),
                    args.AsBool("recursive", true),
                    args.AsBool("includeInstanceDbs", false),
                    args.Get("detail", null),
                    args.Get("culture", null),
                    args.AsInt("network"),
                    args.AsBool("refresh", false));
            }

            if (normalizedMethod == "tia.project.plc.block.code.search")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.SearchPlcCode(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("operand", null),
                    args.Get("pattern", null),
                    args.AsBool("ignoreCase", true),
                    args.Get("access", null),
                    args.Get("names", null),
                    args.Get("groupPath", null),
                    args.Get("nameFilter", null),
                    args.AsBool("recursive", true),
                    args.AsInt("maxHits"));
            }

            if (normalizedMethod == "tia.project.plc.block.call.tree")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetPlcCallTree(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("names", null),
                    args.Get("groupPath", null),
                    args.Get("nameFilter", null),
                    args.AsBool("recursive", true));
            }

            if (normalizedMethod == "tia.project.plc.block.text.search")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.SearchPlcTexts(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "block",
                    args.Get("pattern", null),
                    args.AsBool("ignoreCase", true),
                    args.Get("culture", null),
                    args.Get("scopes", null),
                    args.Get("names", null),
                    args.Get("groupPath", null),
                    args.Get("nameFilter", null),
                    args.AsBool("recursive", true),
                    args.AsBool("includeInstanceDbs", false),
                    args.AsInt("maxHits"));
            }

            if (normalizedMethod == "tia.project.device.online_state.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetOnlineStates(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null));
            }

            if (normalizedMethod == "tia.project.device.go_offline")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GoOffline(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null));
            }

            if (normalizedMethod == "tia.project.plc.block.compile")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.CompilePlcSoftware(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.block.text.set")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.SetPlcText(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "block",
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    null,
                    args.Get("field", null),
                    args.Get("text", null),
                    args.Get("culture", null),
                    args.AsBool("dryRun", false));
            }

            if (normalizedMethod == "tia.project.plc.block.text.edit")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.EditPlcTexts(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "block",
                    args.Get("edits", null),
                    args.AsBool("dryRun", true),
                    args.AsBool("compileAfter", true));
            }

            if (normalizedMethod == "tia.project.plc.block.import")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ImportPlcBlocks(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("groupPath", null) ?? args.Get("group", null),
                    args.Get("sourcePath", null) ?? args.Get("importPath", null),
                    args.Get("importMode", null) ?? args.Get("mode", null));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.create")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.CreatePlcTagTable(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.tag.create")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.CreatePlcTagMember(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "tag",
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("tagName", null),
                    args.Get("dataType", null),
                    args.Get("logicalAddress", null),
                    args.Get("comment", null),
                    args.Get("culture", null),
                    args.Get("tags", null));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.tag.set")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.SetPlcTagMember(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "tag",
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("tagName", null),
                    args.Get("newName", null),
                    args.Get("dataType", null),
                    args.Get("logicalAddress", null),
                    args.Get("comment", null),
                    args.Get("culture", null),
                    args.Get("externalAccessible", null),
                    args.Get("externalVisible", null),
                    args.Get("externalWritable", null));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.tag.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.DeletePlcTagMember(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "tag",
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("tagName", null));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.constant.create")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.CreatePlcTagMember(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "constant",
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("constantName", null),
                    args.Get("dataType", null),
                    args.Get("value", null),
                    args.Get("comment", null),
                    args.Get("culture", null),
                    args.Get("constants", null));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.constant.set")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.SetPlcTagMember(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "constant",
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("constantName", null),
                    args.Get("newName", null),
                    args.Get("dataType", null),
                    args.Get("value", null),
                    args.Get("comment", null),
                    args.Get("culture", null),
                    null,
                    null,
                    null);
            }

            if (normalizedMethod == "tia.project.plc.tag_table.constant.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.DeletePlcTagMember(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "constant",
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("constantName", null));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.system_constant.list")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ListPlcSystemConstants(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.plc.block.create")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.CreatePlcBlock(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("blockType", null),
                    args.Get("number", null),
                    args.Get("programmingLanguage", null),
                    args.Get("instanceOf", null));
            }

            if (normalizedMethod == "tia.project.plc.block.protection")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ProtectPlcBlock(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("action", null),
                    args.Get("password", null),
                    args.Get("newPassword", null));
            }

            if (normalizedMethod == "tia.project.plc.block.compare")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ComparePlcSoftware(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("targetDevice", null),
                    args.AsBool("online", false),
                    args.AsBool("includeIdentical", false),
                    args.AsInt("maxDepth") ?? 0);
            }

            if (normalizedMethod == "tia.project.plc.technology_object.hardware_connection.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetTechnologyObjectHardwareConnections(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.technology_object.hardware_connection.connect")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ConnectTechnologyObjectHardware(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("groupPath", null), args.Get("interface", null),
                    new TiaOpennessPlcSoftwareOperations.TechnologyHardwareTarget
                    {
                        TargetDevice = args.Get("targetDevice", null),
                        DeviceItem = args.Get("deviceItem", null),
                        InputDeviceItem = args.Get("inputDeviceItem", null),
                        OutputDeviceItem = args.Get("outputDeviceItem", null),
                        ChannelIndex = args.AsInt("channelIndex"),
                        InputAddress = args.AsInt("inputAddress"),
                        OutputAddress = args.AsInt("outputAddress"),
                        Address = args.AsInt("address"),
                        DbMember = args.Get("dbMember", null),
                        PlcTag = args.Get("plcTag", null),
                        ConnectOption = args.Get("connectOption", null)
                    });
            }

            if (normalizedMethod == "tia.project.plc.technology_object.hardware_connection.disconnect")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.DisconnectTechnologyObjectHardware(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("groupPath", null), args.Get("interface", null));
            }

            if (normalizedMethod == "tia.project.plc.block.cross_reference_list")
            {
                return PlcCrossReferenceList(args, "block");
            }

            if (normalizedMethod == "tia.project.plc.type.cross_reference_list")
            {
                return PlcCrossReferenceList(args, "type");
            }

            if (normalizedMethod == "tia.project.plc.tag_table.cross_reference_list")
            {
                return PlcCrossReferenceList(args, "tagTable");
            }

            if (normalizedMethod == "tia.project.plc.block.member.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetDbMembers(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("member", null),
                    args.AsInt("maxDepth") ?? 0);
            }

            if (normalizedMethod == "tia.project.plc.block.member.set")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.SetDbMembers(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("members", null));
            }

            if (normalizedMethod == "tia.project.plc.block.checksum.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetPlcChecksums(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null));
            }

            if (normalizedMethod == "tia.project.plc.block.unit.list")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ListPlcUnits(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null));
            }

            if (normalizedMethod == "tia.project.plc.block.unit.create")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.CreatePlcUnit(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.plc.block.unit.set")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.SetPlcUnit(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("newName", null),
                    args.Get("author", null),
                    args.Get("comment", null),
                    args.Get("culture", null),
                    args.Get("namespacePreset", null));
            }

            if (normalizedMethod == "tia.project.plc.block.unit.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.DeletePlcUnit(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.plc.block.memory_list")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ListPlcBlockMemory(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("names", null),
                    args.Get("groupPath", null),
                    args.Get("nameFilter", null),
                    args.AsBool("includeSystemBlocks", true));
            }

            if (normalizedMethod == "tia.project.plc.block.attribute.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetPlcAttributes(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "block",
                    args.Get("name", null),
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.block.attribute.set")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.SetPlcAttributes(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "block",
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("attributes", null));
            }

            if (normalizedMethod == "tia.project.plc.type.attribute.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetPlcAttributes(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "type",
                    args.Get("name", null),
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.type.attribute.set")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.SetPlcAttributes(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "type",
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("attributes", null));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.attribute.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetPlcAttributes(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "tagTable",
                    args.Get("name", null),
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.attribute.set")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.SetPlcAttributes(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "tagTable",
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("attributes", null));
            }

            if (normalizedMethod == "tia.project.plc.watch_table.attribute.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetPlcAttributes(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "watchTable",
                    args.Get("name", null),
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.watch_table.attribute.set")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.SetPlcAttributes(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "watchTable",
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("attributes", null));
            }

            if (normalizedMethod == "tia.project.plc.technology_object.attribute.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetPlcAttributes(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "technologyObject",
                    args.Get("name", null),
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.technology_object.attribute.set")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.SetPlcAttributes(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "technologyObject",
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("attributes", null));
            }

            if (normalizedMethod == "tia.project.plc.block.fingerprint.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetPlcFingerprints(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "block",
                    args.Get("name", null),
                    args.Get("names", null),
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.block.document.export")
            {
                EnsurePortalConnected();
                return WithSummaryOnly(args, TiaOpennessPlcSoftwareOperations.ExportPlcDocuments(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "block",
                    args.Get("name", null),
                    args.Get("names", null),
                    args.Get("groupPath", null),
                    args.Get("nameFilter", null),
                    args.AsBool("recursive", true),
                    args.Get("targetPath", null)));
            }

            if (normalizedMethod == "tia.project.plc.block.document.import")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ImportPlcDocuments(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "block",
                    args.Get("sourcePath", null),
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("importMode", null));
            }

            if (normalizedMethod == "tia.project.plc.type.fingerprint.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetPlcFingerprints(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "type",
                    args.Get("name", null),
                    args.Get("names", null),
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.type.document.export")
            {
                EnsurePortalConnected();
                return WithSummaryOnly(args, TiaOpennessPlcSoftwareOperations.ExportPlcDocuments(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "type",
                    args.Get("name", null),
                    args.Get("names", null),
                    args.Get("groupPath", null),
                    args.Get("nameFilter", null),
                    args.AsBool("recursive", true),
                    args.Get("targetPath", null)));
            }

            if (normalizedMethod == "tia.project.plc.type.document.import")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ImportPlcDocuments(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "type",
                    args.Get("sourcePath", null),
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("importMode", null));
            }

            if (normalizedMethod == "tia.project.plc.watch_table.list")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ListPlcKind(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "watchTable",
                    args.Get("groupPath", null),
                    args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.plc.watch_table.export")
            {
                EnsurePortalConnected();
                return WithSummaryOnly(args, TiaOpennessPlcSoftwareOperations.ExportPlcKind(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "watchTable",
                    args.Get("name", null),
                    args.Get("names", null),
                    args.Get("groupPath", null),
                    args.Get("nameFilter", null),
                    args.AsBool("recursive", true),
                    args.Get("targetPath", null),
                    args.AsBool("overwrite", true),
                    args.Get("exportMode", null)));
            }

            if (normalizedMethod == "tia.project.plc.watch_table.import")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ImportPlcKind(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "watchTable",
                    args.Get("groupPath", null),
                    args.Get("sourcePath", null),
                    args.Get("importMode", null));
            }

            if (normalizedMethod == "tia.project.plc.watch_table.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.DeletePlcKind(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "watchTable",
                    args.Get("name", null),
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.watch_table.group.list")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ListPlcKindGroups(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "watchTable",
                    args.Get("groupPath", null),
                    args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.plc.watch_table.group.create")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.CreatePlcKindGroup(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "watchTable",
                    args.Get("name", null),
                    args.Get("parentGroupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.watch_table.group.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.DeletePlcKindGroup(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "watchTable",
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.watch_table.group.rename")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.RenamePlcKindGroup(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "watchTable",
                    args.Get("groupPath", null),
                    args.Get("newName", null));
            }

            if (normalizedMethod == "tia.project.plc.technology_object.list")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ListPlcKind(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "technologyObject",
                    args.Get("groupPath", null),
                    args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.plc.technology_object.export")
            {
                EnsurePortalConnected();
                return WithSummaryOnly(args, TiaOpennessPlcSoftwareOperations.ExportPlcKind(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "technologyObject",
                    args.Get("name", null),
                    args.Get("names", null),
                    args.Get("groupPath", null),
                    args.Get("nameFilter", null),
                    args.AsBool("recursive", true),
                    args.Get("targetPath", null),
                    args.AsBool("overwrite", true),
                    args.Get("exportMode", null)));
            }

            if (normalizedMethod == "tia.project.plc.technology_object.import")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ImportPlcKind(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "technologyObject",
                    args.Get("groupPath", null),
                    args.Get("sourcePath", null),
                    args.Get("importMode", null));
            }

            if (normalizedMethod == "tia.project.plc.technology_object.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.DeletePlcKind(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "technologyObject",
                    args.Get("name", null),
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.technology_object.group.list")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ListPlcKindGroups(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "technologyObject",
                    args.Get("groupPath", null),
                    args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.plc.technology_object.group.create")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.CreatePlcKindGroup(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "technologyObject",
                    args.Get("name", null),
                    args.Get("parentGroupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.technology_object.group.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.DeletePlcKindGroup(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "technologyObject",
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.technology_object.group.rename")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.RenamePlcKindGroup(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "technologyObject",
                    args.Get("groupPath", null),
                    args.Get("newName", null));
            }

            if (normalizedMethod == "tia.project.plc.watch_table.create")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.CreatePlcWatchTable(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.watch_table.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetPlcWatchTable(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.watch_table.entry.add")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.AddPlcWatchTableEntry(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("entry", null));
            }

            if (normalizedMethod == "tia.project.plc.watch_table.entry.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.DeletePlcWatchTableEntry(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("index", null),
                    args.Get("entryName", null));
            }

            if (normalizedMethod == "tia.project.plc.technology_object.create")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.CreatePlcTechnologyObject(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("toType", null),
                    args.Get("toVersion", null));
            }

            if (normalizedMethod == "tia.project.plc.technology_object.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetPlcTechnologyObject(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("parameterFilter", null),
                    args.AsInt("maxParameters") ?? 0);
            }

            if (normalizedMethod == "tia.project.plc.technology_object.parameter.set")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.SetPlcTechnologyObjectParameters(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("parameters", null));
            }

            if (normalizedMethod == "tia.project.plc.block.document.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetPlcDocument(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "block",
                    args.Get("name", null),
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.block.document.write")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.WritePlcDocument(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "block",
                    ReadSdSourceArg(args, out var sdResources),
                    args.Get("resources", null) ?? sdResources,
                    args.Get("groupPath", null),
                    args.AsBool("compileAfter", true));
            }

            if (normalizedMethod == "tia.project.plc.type.document.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetPlcDocument(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "type",
                    args.Get("name", null),
                    args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.plc.type.document.write")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.WritePlcDocument(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "type",
                    ReadSdSourceArg(args, out var sdResources),
                    args.Get("resources", null) ?? sdResources,
                    args.Get("groupPath", null),
                    args.AsBool("compileAfter", true));
            }

            if (normalizedMethod == "tia.project.plc.block.network.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetPlcNetworks(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.AsInt("network") ?? 0);
            }

            if (normalizedMethod == "tia.project.plc.block.network.write")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.WritePlcNetworks(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("mode", null),
                    args.AsInt("index") ?? 0,
                    args.AsInt("count") ?? 0,
                    args.Get("networks", null),
                    args.Get("culture", null),
                    args.AsBool("compileAfter", true),
                    args.AsBool("keepOnError", false));
            }

            if (normalizedMethod == "tia.project.device.connection.targets")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetConnectionTargets(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.AsBool("scanAccessible", false));
            }

            if (normalizedMethod == "tia.project.device.connection.configure")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ConfigureConnection(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("mode", null),
                    args.Get("pcInterface", null),
                    args.AsInt("pcInterfaceNumber") ?? 0,
                    args.Get("targetInterface", null));
            }

            if (normalizedMethod == "tia.project.device.go_online")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GoOnline(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("mode", null),
                    args.Get("pcInterface", null),
                    args.AsInt("pcInterfaceNumber") ?? 0,
                    args.Get("targetInterface", null),
                    args.AsBool("trustCertificate", false),
                    args.Get("targetAddress", null),
                    TiaOpennessDownloadSupport.CpuCredentials.From(args.Get("password", null), args.Get("userName", null), args.Get("userType", null)),
                    args.Get("stationPart", null));
            }

            if (normalizedMethod == "tia.project.device.upload")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.UploadStation(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("targetAddress", null),
                    args.Get("mode", null),
                    args.Get("pcInterface", null),
                    args.AsInt("pcInterfaceNumber") ?? 0,
                    args.AsBool("dryRun", true),
                    TiaOpennessDownloadSupport.CpuCredentials.From(args.Get("password", null), args.Get("userName", null), args.Get("userType", null)),
                    args.AsBool("trustCertificate", false));
            }

            if (normalizedMethod == "tia.project.device.download")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.DownloadPlc(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("options", null),
                    args.Get("mode", null),
                    args.Get("pcInterface", null),
                    args.AsInt("pcInterfaceNumber") ?? 0,
                    args.Get("targetInterface", null),
                    args.Get("expectedAddress", null),
                    args.AsBool("trustCertificate", false),
                    TiaOpennessDownloadSupport.CpuCredentials.From(args.Get("password", null), args.Get("userName", null), args.Get("userType", null),
                        args.Get("masterSecretPassword", null), args.Get("blockBindingPassword", null)),
                    args.HasArgument("startAfterDownload") ? args.AsBool("startAfterDownload", true) : (bool?)null,
                    args.Get("userManagementData", null),
                    args.Get("stationPart", null),
                    args.Get("skipWebApplications", null),
                    args.HasArgument("waitOnReboot") ? args.AsBool("waitOnReboot", true) : (bool?)null);
            }

            if (normalizedMethod == "tia.project.device.download_to_folder")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.DownloadPlcToFolder(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("targetDirectory", null),
                    args.AsBool("simulation", false));
            }

            if (normalizedMethod == "tia.project.device.plc_simulation.set")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.SetPlcSimulationSupport(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    null,
                    args.HasArgument("enabled") ? args.AsBool("enabled", true) : (bool?)null,
                    args.HasArgument("virtualPlc") ? args.AsBool("virtualPlc", false) : (bool?)null);
            }

            if (normalizedMethod == "tia.project.plc.block.source.import")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ImportPlcExternalSources(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("groupPath", null),
                    args.Get("sourcePath", null),
                    args.AsBool("keepSources", false),
                    args.Get("sources", null),
                    args.HasArgument("sourceText") ? args.Get("sourceText", string.Empty) : null,
                    args.Get("fileName", null));
            }

            if (normalizedMethod == "tia.project.plc.block.source.export")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ExportPlcExternalSources(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("names", null),
                    args.Get("groupPath", null),
                    args.Get("nameFilter", null),
                    args.AsBool("recursive", true),
                    args.Get("targetPath", null),
                    args.AsBool("withDependencies", false),
                    args.AsBool("overwrite", true));
            }

            if (normalizedMethod == "tia.project.plc.block.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.DeletePlcBlock(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null) ?? args.Get("blockName", null),
                    args.Get("groupPath", null) ?? args.Get("group", null));
            }

            if (normalizedMethod == "tia.project.plc.block.group.list")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ListPlcBlockGroups(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("groupPath", null) ?? args.Get("group", null),
                    args.Get("nameFilter", null) ?? args.Get("filter", null));
            }

            if (normalizedMethod == "tia.project.plc.block.group.create")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.CreatePlcBlockGroup(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("parentGroupPath", null)
                        ?? args.Get("parentGroup", null)
                        ?? args.Get("groupPath", null)
                        ?? args.Get("group", null));
            }

            if (normalizedMethod == "tia.project.plc.block.group.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.DeletePlcBlockGroup(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("groupPath", null) ?? args.Get("group", null));
            }

            if (normalizedMethod == "tia.project.plc.block.group.rename")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.RenamePlcBlockGroup(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("groupPath", null) ?? args.Get("group", null),
                    args.Get("newName", null));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.list")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ListPlcTagTables(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("groupPath", null) ?? args.Get("group", null),
                    args.Get("nameFilter", null) ?? args.Get("filter", null));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.export")
            {
                EnsurePortalConnected();
                return WithSummaryOnly(args, TiaOpennessPlcSoftwareOperations.ExportPlcTagTable(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null) ?? args.Get("tableName", null),
                    args.Get("names", null),
                    args.Get("groupPath", null) ?? args.Get("group", null),
                    args.Get("nameFilter", null),
                    args.AsBool("recursive", true),
                    args.Get("targetPath", null) ?? args.Get("exportPath", null),
                    args.AsBool("overwrite", true),
                    args.Get("exportMode", null) ?? args.Get("mode", null)));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetPlcObject(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "tagTable",
                    args.Get("name", null),
                    args.Get("names", null),
                    args.Get("groupPath", null),
                    args.Get("nameFilter", null),
                    args.AsBool("recursive", true),
                    false,
                    args.Get("detail", null),
                    args.Get("culture", null),
                    null,
                    args.AsBool("refresh", false));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.text.search")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.SearchPlcTexts(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "tagTable",
                    args.Get("pattern", null),
                    args.AsBool("ignoreCase", true),
                    args.Get("culture", null),
                    args.Get("scopes", null),
                    args.Get("names", null),
                    args.Get("groupPath", null),
                    args.Get("nameFilter", null),
                    args.AsBool("recursive", true),
                    false,
                    args.AsInt("maxHits"));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.text.set")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.SetPlcText(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "tagTable",
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    args.Get("tagName", null),
                    "comment",
                    args.Get("text", null),
                    args.Get("culture", null),
                    args.AsBool("dryRun", false));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.text.edit")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.EditPlcTexts(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "tagTable",
                    args.Get("edits", null),
                    args.AsBool("dryRun", true),
                    false);
            }

            if (normalizedMethod == "tia.project.plc.tag_table.import")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ImportPlcTagTables(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("groupPath", null) ?? args.Get("group", null),
                    args.Get("sourcePath", null) ?? args.Get("importPath", null),
                    args.Get("importMode", null) ?? args.Get("mode", null));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.DeletePlcTagTable(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null) ?? args.Get("tableName", null),
                    args.Get("groupPath", null) ?? args.Get("group", null));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.group.list")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ListPlcTagTableGroups(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("groupPath", null) ?? args.Get("group", null),
                    args.Get("nameFilter", null) ?? args.Get("filter", null));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.group.create")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.CreatePlcTagTableGroup(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("parentGroupPath", null)
                        ?? args.Get("parentGroup", null)
                        ?? args.Get("groupPath", null)
                        ?? args.Get("group", null));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.group.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.DeletePlcTagTableGroup(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("groupPath", null) ?? args.Get("group", null));
            }

            if (normalizedMethod == "tia.project.plc.tag_table.group.rename")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.RenamePlcTagTableGroup(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("groupPath", null) ?? args.Get("group", null),
                    args.Get("newName", null));
            }

            if (normalizedMethod == "tia.project.plc.type.list")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ListPlcTypes(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("groupPath", null) ?? args.Get("group", null),
                    args.Get("nameFilter", null) ?? args.Get("filter", null),
                    args.AsBool("includeSystemTypes", false));
            }

            if (normalizedMethod == "tia.project.plc.type.export")
            {
                EnsurePortalConnected();
                return WithSummaryOnly(args, TiaOpennessPlcSoftwareOperations.ExportPlcType(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null) ?? args.Get("typeName", null),
                    args.Get("names", null),
                    args.Get("groupPath", null) ?? args.Get("group", null),
                    args.Get("nameFilter", null),
                    args.AsBool("recursive", true),
                    args.Get("targetPath", null) ?? args.Get("exportPath", null),
                    args.AsBool("overwrite", true),
                    args.Get("exportMode", null) ?? args.Get("mode", null)));
            }

            if (normalizedMethod == "tia.project.plc.type.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.GetPlcObject(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "type",
                    args.Get("name", null),
                    args.Get("names", null),
                    args.Get("groupPath", null),
                    args.Get("nameFilter", null),
                    args.AsBool("recursive", true),
                    false,
                    args.Get("detail", null),
                    args.Get("culture", null),
                    null,
                    args.AsBool("refresh", false));
            }

            if (normalizedMethod == "tia.project.plc.type.text.search")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.SearchPlcTexts(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "type",
                    args.Get("pattern", null),
                    args.AsBool("ignoreCase", true),
                    args.Get("culture", null),
                    args.Get("scopes", null),
                    args.Get("names", null),
                    args.Get("groupPath", null),
                    args.Get("nameFilter", null),
                    args.AsBool("recursive", true),
                    false,
                    args.AsInt("maxHits"));
            }

            if (normalizedMethod == "tia.project.plc.type.text.set")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.SetPlcText(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    "type",
                    args.Get("name", null),
                    args.Get("groupPath", null),
                    null,
                    args.Get("field", null),
                    args.Get("text", null),
                    args.Get("culture", null),
                    args.AsBool("dryRun", false));
            }

            if (normalizedMethod == "tia.project.plc.type.import")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ImportPlcTypes(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("groupPath", null) ?? args.Get("group", null),
                    args.Get("sourcePath", null) ?? args.Get("importPath", null),
                    args.Get("importMode", null) ?? args.Get("mode", null));
            }

            if (normalizedMethod == "tia.project.plc.type.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.DeletePlcType(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null) ?? args.Get("typeName", null),
                    args.Get("groupPath", null) ?? args.Get("group", null));
            }

            if (normalizedMethod == "tia.project.plc.type.group.list")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.ListPlcTypeGroups(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("groupPath", null) ?? args.Get("group", null),
                    args.Get("nameFilter", null) ?? args.Get("filter", null));
            }

            if (normalizedMethod == "tia.project.plc.type.group.create")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.CreatePlcTypeGroup(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("name", null),
                    args.Get("parentGroupPath", null)
                        ?? args.Get("parentGroup", null)
                        ?? args.Get("groupPath", null)
                        ?? args.Get("group", null));
            }

            if (normalizedMethod == "tia.project.plc.type.group.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.DeletePlcTypeGroup(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("groupPath", null) ?? args.Get("group", null));
            }

            if (normalizedMethod == "tia.project.plc.type.group.rename")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.RenamePlcTypeGroup(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("groupPath", null) ?? args.Get("group", null),
                    args.Get("newName", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListScreens(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("groupPath", null), args.Get("nameFilter", null) ?? args.Get("filter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.create")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreateScreen(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.DeleteScreen(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetScreens(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("names", null), args.Get("groupPath", null),
                    args.Get("nameFilter", null), args.AsBool("recursive", true), args.Get("detail", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.item.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListScreenItems(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("screenName", null), args.Get("nameFilter", null) ?? args.Get("filter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.item.create")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreateScreenItem(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("screenName", null), args.Get("name", null), args.Get("itemType", null),
                    args.Get("attributes", null), args.Get("language", null), args.Get("containedType", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.item.delete")
            {
                EnsurePortalConnected();
                return RunOnScreenItems(args, normalizedMethod, itemName => TiaOpennessHmiUnifiedOperations.DeleteScreenItem(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("screenName", null), itemName), args.AsBool("dryRun", true));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.item.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetScreenItem(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("screenName", null), args.Get("name", null), args.Get("detail", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.item.set")
            {
                EnsurePortalConnected();
                return RunOnScreenItems(args, normalizedMethod, itemName => TiaOpennessHmiUnifiedOperations.SetScreenItem(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("screenName", null), itemName,
                    args.Get("attribute", null), args.Get("value", null),
                    args.Get("language", null), args.Get("attributes", null)));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.item.bind_tag")
            {
                EnsurePortalConnected();
                return RunOnScreenItems(args, normalizedMethod, itemName => TiaOpennessHmiUnifiedOperations.BindScreenItemTag(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("screenName", null), itemName,
                    args.Get("binding", null), TiaOpennessHmiUnifiedOperations.ExpandItemPlaceholders(args.Get("tagName", null), itemName),
                    args.Get("tagTable", null), args.Get("propertyName", null),
                    args.Get("evaluationType", null), args.Get("colorFalse", null),
                    args.Get("colorTrue", null), args.Get("bitPosition", null),
                    args.Get("rangeEntries", null), args.Get("threshold", null),
                    args.Get("valueAbove", null), args.Get("valueBelow", null)));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.item.event_create")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreateScreenEvent(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("screenName", null), args.Get("name", null),
                    args.Get("eventType", null), args.Get("script", null), args.Get("propertyName", null),
                    args.Get("systemFunction", null), args.Get("systemFunctionArgs", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.item.bind_script")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.BindScreenItemScript(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("screenName", null), args.Get("name", null),
                    args.Get("propertyName", null), args.Get("script", null), args.Get("globalDefinition", null),
                    args.Get("triggerType", null), args.Get("triggerTags", null), args.Get("customDuration", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.item.unbind")
            {
                EnsurePortalConnected();
                return RunOnScreenItems(args, normalizedMethod, itemName => TiaOpennessHmiUnifiedOperations.UnbindScreenItemProperty(
                    TiaOpennessHmiUnifiedOperations.ResolvePartRoot(
                        _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null), "screen",
                        args.Get("screenName", null), itemName, null, normalizedMethod),
                    args.Get("propertyName", null)));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.faceplate_interface_copy")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CopyFaceplateInterface(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("screenName", null), args.Get("source", null), args.Get("targets", null),
                    args.Get("properties", null), args.Get("tagReplace", null), args.AsBool("dryRun", true));
            }

            if (normalizedMethod == "tia.project.hmi_unified.software.download")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.DownloadSoftware(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("mode", null), args.Get("pcInterface", null), args.Get("targetInterface", null),
                    args.Get("targetAddress", null), args.Get("downloadOptions", null), args.Get("dryRun", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.software.download_info")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetDownloadInfo(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.resize")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ResizeScreen(
                    TiaOpennessHmiUnifiedOperations.ResolvePartRoot(
                        _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null), "screen",
                        args.Get("screenName", null), null, null, normalizedMethod));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.part.get")
            {
                EnsurePortalConnected();
                var partRoot = TiaOpennessHmiUnifiedOperations.ResolvePartRoot(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "screen", args.Get("screenName", null), args.Get("name", null), null, normalizedMethod);
                return TiaOpennessHmiUnifiedOperations.GetPart(partRoot, args.Get("partPath", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.part.create")
            {
                EnsurePortalConnected();
                var partRoot = TiaOpennessHmiUnifiedOperations.ResolvePartRoot(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "screen", args.Get("screenName", null), args.Get("name", null), null, normalizedMethod);
                return TiaOpennessHmiUnifiedOperations.CreatePart(
                    partRoot, args.Get("partPath", null), args.Get("partName", null), args.Get("value", null), args.Get("partType", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.part.set")
            {
                EnsurePortalConnected();
                var partRoot = TiaOpennessHmiUnifiedOperations.ResolvePartRoot(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "screen", args.Get("screenName", null), args.Get("name", null), null, normalizedMethod);
                return TiaOpennessHmiUnifiedOperations.SetPart(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), partRoot, args.Get("partPath", null),
                    args.Get("attribute", null), args.Get("value", null), args.Get("language", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.part.delete")
            {
                EnsurePortalConnected();
                var partRoot = TiaOpennessHmiUnifiedOperations.ResolvePartRoot(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "screen", args.Get("screenName", null), args.Get("name", null), null, normalizedMethod);
                return TiaOpennessHmiUnifiedOperations.DeletePart(partRoot, args.Get("partPath", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag.part.get")
            {
                EnsurePortalConnected();
                var partRoot = TiaOpennessHmiUnifiedOperations.ResolvePartRoot(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "tag", null, args.Get("name", null), args.Get("tagTable", null), normalizedMethod);
                return TiaOpennessHmiUnifiedOperations.GetPart(partRoot, args.Get("partPath", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag.part.create")
            {
                EnsurePortalConnected();
                var partRoot = TiaOpennessHmiUnifiedOperations.ResolvePartRoot(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "tag", null, args.Get("name", null), args.Get("tagTable", null), normalizedMethod);
                return TiaOpennessHmiUnifiedOperations.CreatePart(
                    partRoot, args.Get("partPath", null), args.Get("partName", null), args.Get("value", null), args.Get("partType", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag.part.set")
            {
                EnsurePortalConnected();
                var partRoot = TiaOpennessHmiUnifiedOperations.ResolvePartRoot(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "tag", null, args.Get("name", null), args.Get("tagTable", null), normalizedMethod);
                return TiaOpennessHmiUnifiedOperations.SetPart(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), partRoot, args.Get("partPath", null),
                    args.Get("attribute", null), args.Get("value", null), args.Get("language", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag.part.delete")
            {
                EnsurePortalConnected();
                var partRoot = TiaOpennessHmiUnifiedOperations.ResolvePartRoot(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "tag", null, args.Get("name", null), args.Get("tagTable", null), normalizedMethod);
                return TiaOpennessHmiUnifiedOperations.DeletePart(partRoot, args.Get("partPath", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.connection.part.get")
            {
                EnsurePortalConnected();
                var partRoot = TiaOpennessHmiUnifiedOperations.ResolvePartRoot(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "connection", null, args.Get("name", null), null, normalizedMethod);
                return TiaOpennessHmiUnifiedOperations.GetPart(partRoot, args.Get("partPath", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.connection.part.create")
            {
                EnsurePortalConnected();
                var partRoot = TiaOpennessHmiUnifiedOperations.ResolvePartRoot(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "connection", null, args.Get("name", null), null, normalizedMethod);
                return TiaOpennessHmiUnifiedOperations.CreatePart(
                    partRoot, args.Get("partPath", null), args.Get("partName", null), args.Get("value", null), args.Get("partType", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.connection.part.set")
            {
                EnsurePortalConnected();
                var partRoot = TiaOpennessHmiUnifiedOperations.ResolvePartRoot(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "connection", null, args.Get("name", null), null, normalizedMethod);
                return TiaOpennessHmiUnifiedOperations.SetPart(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), partRoot, args.Get("partPath", null),
                    args.Get("attribute", null), args.Get("value", null), args.Get("language", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.connection.part.delete")
            {
                EnsurePortalConnected();
                var partRoot = TiaOpennessHmiUnifiedOperations.ResolvePartRoot(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "connection", null, args.Get("name", null), null, normalizedMethod);
                return TiaOpennessHmiUnifiedOperations.DeletePart(partRoot, args.Get("partPath", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.script.search")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.SearchScreenScripts(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("pattern", null), args.AsBool("ignoreCase", true), args.Get("names", null),
                    args.Get("groupPath", null), args.Get("nameFilter", null), args.AsBool("recursive", true),
                    args.AsInt("maxHits"));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.script.edit")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.EditScreenScripts(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("edits", null), args.AsBool("dryRun", true));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.group.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListScreenGroups(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("nameFilter", null) ?? args.Get("filter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.group.create")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreateScreenGroup(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.group.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.DeleteScreenGroup(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.export_xml")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ExportScreenXml(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("exportDir", null), args.Get("fileName", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.import_xml")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ImportScreenXml(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("importDir", null), args.Get("fileName", null),
                    args.Get("justification", null), args.Get("missingOperation", null), args.AsBool("confirmReplace", false),
                    args.AsBool("applyAsDirect", false), args.AsBool("saveFirst", false));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListTags(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("tagTable", null), args.Get("nameFilter", null) ?? args.Get("filter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag.create")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreateTag(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("tagTable", null),
                    args.Get("connection", null), args.Get("plcTag", null), args.Get("dataType", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag.create_from_plc")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreateTagsFromPlc(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("plcDevice", null), args.Get("plcBlock", null), args.Get("connection", null),
                    args.Get("tagTable", null), args.Get("namePrefix", null), args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.DeleteTag(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("tagTable", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetTags(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("names", null), args.Get("tagTable", null),
                    args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag.set")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.SetTag(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("tagTable", null), args.Get("attribute", null),
                    args.Get("value", null), args.Get("language", null), args.Get("attributes", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag_table.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListTagTables(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("nameFilter", null) ?? args.Get("filter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag_table.create")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreateTagTable(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag_table.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.DeleteTagTable(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag_table.export")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ExportTags(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("exportDir", null), args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag_table.import")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ImportTags(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("importDir", null), args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag_table.export_xml")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ExportTagTableXml(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("exportDir", null), args.Get("fileName", null),
                    ParseOptionalBool(args.Get("includeAlarms", null)));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag_table.import_xml")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ImportTagTableXml(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("importDir", null), args.Get("fileName", null),
                    ParseOptionalBool(args.Get("includeAlarms", null)),
                    args.Get("justification", null), args.Get("missingOperation", null), args.AsBool("confirmReplace", false),
                    args.AsBool("saveFirst", false));
            }

            if (normalizedMethod == "tia.project.hmi_unified.connection.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListConnections(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.connection.create")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreateConnection(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("communicationDriver", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.connection.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetConnection(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.connection.set")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.SetConnection(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("attribute", null), args.Get("value", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.connection.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.DeleteConnection(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.validate")
            {
                return HmiUnifiedCheck(args, "screen", true);
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag.validate")
            {
                return HmiUnifiedCheck(args, "tag", true);
            }

            if (normalizedMethod == "tia.project.hmi_unified.connection.validate")
            {
                return HmiUnifiedCheck(args, "connection", true);
            }

            if (normalizedMethod == "tia.project.hmi_unified.alarm_class.validate")
            {
                return HmiUnifiedCheck(args, "alarm_class", true);
            }

            if (normalizedMethod == "tia.project.hmi_unified.discrete_alarm.validate")
            {
                return HmiUnifiedCheck(args, "discrete_alarm", true);
            }

            if (normalizedMethod == "tia.project.hmi_unified.analog_alarm.validate")
            {
                return HmiUnifiedCheck(args, "analog_alarm", true);
            }

            if (normalizedMethod == "tia.project.hmi_unified.data_log.validate")
            {
                return HmiUnifiedCheck(args, "data_log", true);
            }

            if (normalizedMethod == "tia.project.hmi_unified.alarm_log.validate")
            {
                return HmiUnifiedCheck(args, "alarm_log", true);
            }

            if (normalizedMethod == "tia.project.hmi_unified.audit_trail.validate")
            {
                return HmiUnifiedCheck(args, "audit_trail", true);
            }

            if (normalizedMethod == "tia.project.hmi_unified.logging_tag.validate")
            {
                return HmiUnifiedCheck(args, "logging_tag", true);
            }

            if (normalizedMethod == "tia.project.hmi_unified.opc_ua_alarm_type.validate")
            {
                return HmiUnifiedCheck(args, "opc_ua_alarm_type", true);
            }

            if (normalizedMethod == "tia.project.hmi_unified.runtime_setting.validate")
            {
                return HmiUnifiedCheck(args, "runtime_setting", true);
            }

            if (normalizedMethod == "tia.project.hmi_unified.screen.cross_reference_list")
            {
                return HmiUnifiedCheck(args, "screen", false);
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag.cross_reference_list")
            {
                return HmiUnifiedCheck(args, "tag", false);
            }

            if (normalizedMethod == "tia.project.hmi_unified.connection.cross_reference_list")
            {
                return HmiUnifiedCheck(args, "connection", false);
            }

            if (normalizedMethod == "tia.project.hmi_unified.alarm_class.cross_reference_list")
            {
                return HmiUnifiedCheck(args, "alarm_class", false);
            }

            if (normalizedMethod == "tia.project.hmi_unified.discrete_alarm.cross_reference_list")
            {
                return HmiUnifiedCheck(args, "discrete_alarm", false);
            }

            if (normalizedMethod == "tia.project.hmi_unified.analog_alarm.cross_reference_list")
            {
                return HmiUnifiedCheck(args, "analog_alarm", false);
            }

            if (normalizedMethod == "tia.project.hmi_unified.connection.export")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ExportConnection(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("targetPath", null), args.Get("exportMode", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.connection.import")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ImportConnection(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("sourcePath", null), args.Get("importMode", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.alarm_class.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListAlarmClasses(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("nameFilter", null) ?? args.Get("filter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.alarm_class.create")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreateAlarmClass(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.alarm_class.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.DeleteAlarmClass(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.alarm_class.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetAlarmClass(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.discrete_alarm.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListDiscreteAlarms(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("nameFilter", null) ?? args.Get("filter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.discrete_alarm.create")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreateDiscreteAlarm(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null),
                    args.Get("attributes", null), args.Get("alarms", null), args.Get("language", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.discrete_alarm.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.DeleteDiscreteAlarm(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.discrete_alarm.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetAlarms(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "DiscreteAlarms", args.Get("name", null), args.Get("names", null), args.Get("nameFilter", null),
                    IsRawTexts(args) || args.AsBool("includeTexts", false), normalizedMethod, IsRawTexts(args));
            }

            if (normalizedMethod == "tia.project.hmi_unified.discrete_alarm.set")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.SetDiscreteAlarm(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("attribute", null), args.Get("value", null),
                    args.Get("language", null), args.Get("attributes", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.analog_alarm.set")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.SetAnalogAlarm(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("attribute", null), args.Get("value", null),
                    args.Get("language", null), args.Get("attributes", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.alarm_class.set")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.SetAlarmClass(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("attribute", null), args.Get("value", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.analog_alarm.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListAnalogAlarms(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("nameFilter", null) ?? args.Get("filter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.analog_alarm.create")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreateAnalogAlarm(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null),
                    args.Get("attributes", null), args.Get("alarms", null), args.Get("language", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.analog_alarm.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.DeleteAnalogAlarm(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.analog_alarm.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetAlarms(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "AnalogAlarms", args.Get("name", null), args.Get("names", null), args.Get("nameFilter", null),
                    IsRawTexts(args) || args.AsBool("includeTexts", false), normalizedMethod, IsRawTexts(args));
            }

            if (normalizedMethod == "tia.project.hmi_unified.runtime_setting.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetRuntimeSetting(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("scope", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.runtime_setting.set")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.SetRuntimeSetting(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("scope", null), args.Get("attribute", null), args.Get("value", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.language_and_font.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListLanguageAndFonts(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.language_and_font.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetLanguageAndFont(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("index", null), args.Get("language", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.language_and_font.set")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.SetLanguageAndFont(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("index", null), args.Get("language", null),
                    args.Get("attribute", null), args.Get("value", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.data_log.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "data_log", args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.data_log.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "data_log", args.Get("name", null), args.Get("names", null), args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.data_log.create")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreateObject(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "data_log", args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.data_log.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.DeleteObject(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "data_log", args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.data_log.set")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.SetObject(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "data_log", args.Get("name", null), args.Get("attribute", null), args.Get("value", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.alarm_log.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "alarm_log", args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.alarm_log.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "alarm_log", args.Get("name", null), args.Get("names", null), args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.alarm_log.create")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreateObject(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "alarm_log", args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.alarm_log.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.DeleteObject(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "alarm_log", args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.alarm_log.set")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.SetObject(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "alarm_log", args.Get("name", null), args.Get("attribute", null), args.Get("value", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.audit_trail.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "audit_trail", args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.audit_trail.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "audit_trail", args.Get("name", null), args.Get("names", null), args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.audit_trail.set")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.SetObject(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "audit_trail", args.Get("name", null), args.Get("attribute", null), args.Get("value", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.text_list.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "text_list", args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.text_list.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "text_list", args.Get("name", null), args.Get("names", null), args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.text_list.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.DeleteObject(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "text_list", args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.text_list.export")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ExportObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "text_list", args.Get("exportDir", null), args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.text_list.create")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreateTextList(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("entries", null), args.AsBool("replace", false));
            }

            if (normalizedMethod == "tia.project.hmi_unified.text_list.import")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ImportObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "text_list", args.Get("importDir", null), args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.graphic_list.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "graphic_list", args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.graphic_list.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "graphic_list", args.Get("name", null), args.Get("names", null), args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.graphic_list.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.DeleteObject(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "graphic_list", args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.graphic_list.export")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ExportObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "graphic_list", args.Get("exportDir", null), args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.graphic_list.import")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ImportObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "graphic_list", args.Get("importDir", null), args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.system_text_list.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "system_text_list", args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.system_text_list.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "system_text_list", args.Get("name", null), args.Get("names", null), args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.system_text_list.export")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ExportObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "system_text_list", args.Get("exportDir", null), args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.system_text_list.import")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ImportObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "system_text_list", args.Get("importDir", null), args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.script_module.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "script_module", args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.script_module.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "script_module", args.Get("name", null), args.Get("names", null), args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.script_module.export")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ExportObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "script_module", args.Get("exportDir", null), args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.script_module.create")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreateScriptModule(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("code", null), args.Get("globalDefinitions", null), args.AsBool("replace", false));
            }

            if (normalizedMethod == "tia.project.hmi_unified.script_module.import")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ImportObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "script_module", args.Get("importDir", null), args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.alarm_audit_class.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null), "alarm_audit_class", args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.plant_view.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListPlantViews(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.plant_view.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetPlantView(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.plant_view.create")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreatePlantView(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("name", null), args.Get("assignedHmiDevice", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.plant_view.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.DeletePlantView(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.plant_view.set")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.SetPlantView(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("name", null),
                    args.Get("attribute", null), args.Get("value", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.plant_view_node.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListPlantViewNodes(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("plantView", null), args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.plant_view_node.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetPlantViewNode(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("plantView", null), args.Get("nodePath", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.plant_view_node.create")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreatePlantViewNode(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("plantView", null), args.Get("parentPath", null),
                    args.Get("name", null), args.Get("plantObjectType", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.plant_view_node.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.DeletePlantViewNode(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("plantView", null), args.Get("nodePath", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.plant_view_node.set")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.SetPlantViewNode(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("plantView", null), args.Get("nodePath", null),
                    args.Get("attribute", null), args.Get("value", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.plant_object_tag.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListPlantObjectTags(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null), args.Get("plantView", null), args.Get("nodePath", null),
                    args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.plant_object_tag.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetPlantObjectTags(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null), args.Get("plantView", null), args.Get("nodePath", null),
                    args.Get("name", null), args.Get("names", null), args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.plant_object_tag.set")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.SetPlantObjectTag(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null), args.Get("plantView", null), args.Get("nodePath", null),
                    args.Get("name", null), args.Get("member", null), args.Get("attribute", null), args.Get("value", null),
                    args.Get("language", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.system_tag.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "system_tag", args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.system_tag.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "system_tag", args.Get("name", null), args.Get("names", null), args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.opc_ua_alarm_type.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "opc_ua_alarm_type", args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.opc_ua_alarm_type.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetObjects(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "opc_ua_alarm_type", args.Get("name", null), args.Get("names", null), args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.opc_ua_alarm_type.create")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreateOpcUaAlarmType(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("nodeId", null), args.Get("connection", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.opc_ua_alarm_type.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.DeleteObject(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "opc_ua_alarm_type", args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.opc_ua_alarm_type.set")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.SetObject(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    "opc_ua_alarm_type", args.Get("name", null), args.Get("attribute", null), args.Get("value", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.logging_tag.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListLoggingTags(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("tagName", null), args.Get("tagTable", null), args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.logging_tag.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetLoggingTags(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("tagName", null), args.Get("tagTable", null), args.Get("name", null),
                    args.Get("names", null), args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.logging_tag.create")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreateLoggingTag(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("tagName", null), args.Get("tagTable", null), args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.logging_tag.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.DeleteLoggingTag(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("tagName", null), args.Get("tagTable", null), args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.logging_tag.set")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.SetLoggingTag(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("tagName", null), args.Get("tagTable", null), args.Get("name", null),
                    args.Get("attribute", null), args.Get("value", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag_table_group.list")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.ListTagTableGroups(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("nameFilter", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag_table_group.create")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CreateTagTableGroup(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("groupPath", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.tag_table_group.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.DeleteTagTableGroup(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.software.get")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.GetSoftwareSummary(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null));
            }

            if (normalizedMethod == "tia.project.hmi_unified.software.compile")
            {
                EnsurePortalConnected();
                return TiaOpennessHmiUnifiedOperations.CompileSoftware(
                    _opennessAssembly, _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null));
            }

            if (normalizedMethod == "tia.project.compatibility")
            {
                // The session router adds the capabilities and the catalog of the target version to this inventory; it
                // consumes targetVersion and maxTypes (TiaSessionRouter.CompatibilityAsync) before the call gets here.
                _ = args.Get("targetVersion", null);
                _ = args.Get("maxTypes", null);
                EnsurePortalConnected();
                return TiaOpennessDeviceOperations.ListProjectHardwareTypes(_tiaPortalInstance, _tiaPortalType, args.Get("path", null));
            }

            if (normalizedMethod == "tia.project.device.list")
            {
                EnsurePortalConnected();
                return TiaOpennessDeviceOperations.ListDevices(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null));
            }

            if (normalizedMethod == "tia.project.device.get_details")
            {
                EnsurePortalConnected();
                var devKey = args.Get("device", null) ?? args.Get("name", null);
                return TiaOpennessDeviceOperations.GetDeviceDetails(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    devKey,
                    args.AsInt("maxDepth"));
            }

            if (normalizedMethod == "tia.project.device_item.get_details")
            {
                EnsurePortalConnected();
                var devKey = args.Get("device", null) ?? args.Get("name", null);
                return TiaOpennessDeviceOperations.GetDeviceItemDetails(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    devKey,
                    args.Get("deviceItemPath", null),
                    args.Get("attributeNames", null));
            }

            if (normalizedMethod == "tia.project.device_item.set_details")
            {
                EnsurePortalConnected();
                var devKey = args.Get("device", null) ?? args.Get("name", null);
                return TiaOpennessDeviceOperations.SetDeviceItemDetails(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    devKey,
                    args.Get("deviceItemPath", null),
                    args.Get("attributesJson", null),
                    args.Get("propertiesJson", null));
            }

            if (normalizedMethod == "tia.project.device_item.address.list")
            {
                EnsurePortalConnected();
                var devKey = args.Get("device", null) ?? args.Get("name", null);
                return TiaOpennessDeviceOperations.ListDeviceItemAddresses(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    devKey,
                    args.Get("deviceItemPath", null),
                    args.Get("deviceFilter", null),
                    args.AsBool("includeDiagnosis"));
            }

            if (normalizedMethod == "tia.project.device_item.address.space_list")
            {
                EnsurePortalConnected();
                var devKey = args.Get("device", null) ?? args.Get("name", null);
                return TiaOpennessDeviceOperations.ListDeviceItemAddressSpace(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    devKey,
                    args.Get("deviceItemPath", null),
                    args.Get("ioType", null),
                    args.AsBool("includeDiagnosis"));
            }

            if (normalizedMethod == "tia.project.device_item.address.set_start")
            {
                EnsurePortalConnected();
                var devKey = args.Get("device", null) ?? args.Get("name", null);
                return TiaOpennessDeviceOperations.SetDeviceItemAddressStart(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    devKey,
                    args.Get("deviceItemPath", null),
                    args.Get("startAddress", null),
                    args.Get("ioType", null),
                    args.AsInt("addressIndex"));
            }

            if (normalizedMethod == "tia.project.device_item.address.assign_range")
            {
                EnsurePortalConnected();
                var devKey = args.Get("device", null) ?? args.Get("name", null);
                return TiaOpennessDeviceOperations.AssignDeviceItemAddressRange(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    devKey,
                    args.Get("deviceItemPath", null),
                    args.Get("deviceFilter", null),
                    args.Get("startAddress", null),
                    args.Get("inputStartAddress", null),
                    args.Get("outputStartAddress", null),
                    args.Get("packing", null),
                    args.AsBool("dryRun"),
                    args.AsBool("ignoreForeignConflicts"),
                    args.AsBool("alignWords"));
            }

            if (normalizedMethod == "tia.project.device.create")
            {
                EnsurePortalConnected();
                var newName = args.Get("name", null);
                if (string.IsNullOrWhiteSpace(newName))
                {
                    newName = args.Get("deviceName", null);
                }

                if (string.IsNullOrWhiteSpace(newName))
                {
                    throw new ArgumentException("args.name (or deviceName) is required for tia.project.device.create.");
                }

                if (!string.IsNullOrWhiteSpace(args.Get("transferTemplate", null)))
                {
                    return TiaOpennessDeviceOperations.CreateUnifiedPanelFromTemplate(
                        _tiaPortalInstance,
                        _tiaPortalType,
                        args.Get("path", null),
                        newName,
                        args.Get("deviceType", null),
                        args.Get("transferTemplate", null),
                        args.Get("templateMasterCopy", null),
                        args.Get("parentGroup", null));
                }

                var probeList = ParseFirmwareTryListArg(args.Get("firmwareTryList", null));
                if (probeList != null
                    && !string.IsNullOrWhiteSpace(args.Get("orderNumber", null) ?? args.Get("orderMlfb", null))
                    && string.IsNullOrWhiteSpace(args.Get("cloneTypeFromDevice", null))
                    && string.IsNullOrWhiteSpace(args.Get("deviceType", null))
                    && string.IsNullOrWhiteSpace(args.Get("typeIdentifier", null)))
                {
                    return CreateDeviceWithOrderFirmwareProbes(args, newName.Trim(), probeList);
                }

                return TiaOpennessDeviceOperations.CreateDevice(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("deviceTypeCatalog", null),
                    ResolveDeviceTypeNameForCreate(args),
                    newName,
                    args.Get("parentGroup", null),
                    args.Get("cloneTypeFromDevice", null),
                    args.Get("deviceItem", null));
            }

            if (normalizedMethod.StartsWith(TiaOpennessPlcSoftwareOperations.PlcFeatureMethodPrefix, StringComparison.Ordinal))
            {
                EnsurePortalConnected();
                return TiaOpennessPlcSoftwareOperations.DispatchPlcFeature(
                    normalizedMethod,
                    args,
                    _tiaPortalInstance,
                    _tiaPortalType);
            }

            if (normalizedMethod.StartsWith(TiaOpennessMultiuserOperations.MethodPrefix, StringComparison.Ordinal))
            {
                EnsurePortalConnected();
                return TiaOpennessMultiuserOperations.Dispatch(
                    normalizedMethod,
                    args,
                    _tiaPortalInstance,
                    _tiaPortalType);
            }

            if (normalizedMethod.StartsWith(TiaOpennessVersionControlOperations.MethodPrefix, StringComparison.Ordinal))
            {
                EnsurePortalConnected();
                return TiaOpennessVersionControlOperations.Dispatch(
                    normalizedMethod,
                    args,
                    _tiaPortalInstance,
                    _tiaPortalType);
            }

            if (normalizedMethod.StartsWith(TiaOpennessTestSuiteOperations.MethodPrefix, StringComparison.Ordinal))
            {
                EnsurePortalConnected();
                return TiaOpennessTestSuiteOperations.Dispatch(
                    normalizedMethod,
                    args,
                    _tiaPortalInstance,
                    _tiaPortalType);
            }

            if (normalizedMethod.StartsWith(TiaOpennessSafetyValidationOperations.MethodPrefix, StringComparison.Ordinal))
            {
                EnsurePortalConnected();
                return TiaOpennessSafetyValidationOperations.Dispatch(
                    normalizedMethod,
                    args,
                    _tiaPortalInstance,
                    _tiaPortalType);
            }

            if (normalizedMethod.StartsWith(TiaOpennessHmiClassicOperations.MethodPrefix, StringComparison.Ordinal))
            {
                EnsurePortalConnected();
                return TiaOpennessHmiClassicOperations.Dispatch(
                    normalizedMethod,
                    args,
                    _tiaPortalInstance,
                    _tiaPortalType);
            }

            if (normalizedMethod == "tia.cax.export")
            {
                EnsurePortalConnected();
                return TiaOpennessDeviceOperations.CaxExport(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("targetPath", null),
                    args.AsBool("allMessages", false));
            }

            if (normalizedMethod == "tia.cax.import")
            {
                EnsurePortalConnected();
                return TiaOpennessDeviceOperations.CaxImport(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("sourcePath", null),
                    args.Get("importOption", null),
                    args.AsBool("allMessages", false));
            }

            if (normalizedMethod == "tia.cax.inspect")
            {
                return CaxAmlDocument.Inspect(
                    args.Get("sourcePath", null),
                    args.Get("element", null),
                    args.AsBool("includeTree", false),
                    args.AsInt("maxDepth"));
            }

            if (normalizedMethod.StartsWith(TiaOpennessDeviceOperations.HardwareFeatureMethodPrefix, StringComparison.Ordinal))
            {
                EnsurePortalConnected();
                return TiaOpennessDeviceOperations.DispatchHardwareFeature(
                    normalizedMethod,
                    args,
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType);
            }

            if (normalizedMethod == "tia.project.hardware_type.search")
            {
                EnsurePortalConnected();
                var q = args.Get("query", null);
                if (string.IsNullOrWhiteSpace(q))
                {
                    q = args.Get("q", null);
                }

                return TiaOpennessDeviceOperations.SearchHardwareTypes(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    q,
                    args.AsInt("maxResults"),
                    args.AsBool("refresh", false));
            }

            if (normalizedMethod == "tia.project.hardware_type.catalog_search")
            {
                EnsurePortalConnected();
                var q = args.Get("query", null);
                if (string.IsNullOrWhiteSpace(q))
                {
                    q = args.Get("q", null);
                }

                if (string.IsNullOrWhiteSpace(q))
                {
                    throw new ArgumentException("args.query (or q) is required for hardware_type.catalog_search.");
                }

                return TiaOpennessDeviceOperations.SearchHardwareCatalog(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    q,
                    args.Get("compatibleWith", null),
                    args.AsInt("maxResults"),
                    args.AsInt("maxNodes"),
                    args.AsBool("refresh", false));
            }

            if (normalizedMethod == "tia.project.device.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessDeviceOperations.DeleteDevice(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null));
            }

            if (normalizedMethod == "tia.project.device.move")
            {
                EnsurePortalConnected();
                var tg = args.Get("targetGroup", null) ?? args.Get("targetGroupPath", null)
                    ?? args.Get("parentGroup", null) ?? args.Get("targetParentPath", null);
                return TiaOpennessDeviceOperations.MoveDevice(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    _opennessAssembly,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    tg,
                    args.Get("strategy", null),
                    args.AsBool("dryRun", false));
            }

            if (normalizedMethod == "tia.project.device.rename")
            {
                EnsurePortalConnected();
                return TiaOpennessDeviceOperations.RenameDevice(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("newName", null),
                    args.Get("deviceItemPath", null),
                    args.Get("softwareName", null),
                    args.Get("scope", null));
            }

            if (normalizedMethod == "tia.project.device_item.plug_move")
            {
                EnsurePortalConnected();
                return TiaOpennessDeviceOperations.PlugMoveDeviceItem(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.Get("parentDeviceItemPath", null),
                    args.AsInt("positionNumber"),
                    args.Get("siblingDeviceItemPath", null) ?? args.Get("targetSiblingDeviceItemPath", null));
            }

            if (normalizedMethod == "tia.project.device_item.plug_copy")
            {
                EnsurePortalConnected();
                var pn = args.AsInt("positionNumber");
                if (!pn.HasValue)
                {
                    throw new ArgumentException("args.positionNumber is required for tia.project.device_item.plug_copy.");
                }

                return TiaOpennessDeviceOperations.PlugCopyDeviceItem(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.Get("parentDeviceItemPath", null),
                    pn.Value);
            }

            if (normalizedMethod == "tia.project.device_item.plug_locations.list")
            {
                EnsurePortalConnected();
                return TiaOpennessDeviceOperations.ListPlugLocations(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("parentDeviceItemPath", null) ?? "Rack");
            }

            if (normalizedMethod == "tia.project.device_item.plug_new")
            {
                EnsurePortalConnected();
                var pn = args.AsInt("positionNumber");
                if (!pn.HasValue)
                {
                    throw new ArgumentException("args.positionNumber is required for tia.project.device_item.plug_new.");
                }

                return TiaOpennessDeviceOperations.PlugNewDeviceItem(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("parentDeviceItemPath", null),
                    args.Get("typeIdentifier", null),
                    args.Get("name", null),
                    pn.Value);
            }

            if (normalizedMethod == "tia.project.device_item.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessDeviceOperations.DeleteDeviceItem(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("deviceItemPath", null));
            }

            if (normalizedMethod == "tia.project.device_item.change_type")
            {
                EnsurePortalConnected();
                return TiaOpennessDeviceOperations.ChangeDeviceItemType(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("deviceItemPath", null),
                    args.Get("typeIdentifier", null));
            }

            if (normalizedMethod == "tia.project.device_item.channel.list")
            {
                EnsurePortalConnected();
                return TiaOpennessDeviceOperations.ListDeviceItemChannels(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("deviceItemPath", null));
            }

            if (normalizedMethod == "tia.project.hardware_type.module_search")
            {
                EnsurePortalConnected();
                return TiaOpennessDeviceOperations.SearchModuleTypes(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("typeIdentifier", null));
            }

            if (normalizedMethod == "tia.project.devicegroup.list")
            {
                EnsurePortalConnected();
                return TiaOpennessDeviceOperations.ListDeviceGroups(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null));
            }

            if (normalizedMethod == "tia.project.devicegroup.create")
            {
                EnsurePortalConnected();
                return TiaOpennessDeviceOperations.CreateDeviceUserGroup(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("name", null),
                    args.Get("parentGroup", null));
            }

            if (normalizedMethod == "tia.project.devicegroup.delete")
            {
                EnsurePortalConnected();
                var key = args.Get("groupPath", null);
                if (string.IsNullOrWhiteSpace(key))
                {
                    key = args.Get("name", null);
                }

                return TiaOpennessDeviceOperations.DeleteDeviceUserGroup(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    key);
            }

            if (normalizedMethod == "tia.project.devicegroup.rename")
            {
                EnsurePortalConnected();
                var key = args.Get("groupPath", null);
                if (string.IsNullOrWhiteSpace(key))
                {
                    key = args.Get("name", null);
                }

                return TiaOpennessDeviceOperations.RenameDeviceUserGroup(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    key,
                    args.Get("newName", null));
            }

            if (normalizedMethod == "tia.project.umac.engineering_function_rights.list")
            {
                EnsurePortalConnected();
                return TiaOpennessUmacOperations.ListEngineeringFunctionRights(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null));
            }

            if (normalizedMethod == "tia.project.umac.engineering_function_rights.get")
            {
                EnsurePortalConnected();
                var fr = args.Get("functionRight", null) ?? args.Get("identifier", null);
                return TiaOpennessUmacOperations.GetEngineeringFunctionRight(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    fr);
            }

            if (normalizedMethod == "tia.project.umac.engineering_function_rights.set")
            {
                EnsurePortalConnected();
                var fr = args.Get("functionRight", null) ?? args.Get("identifier", null);
                return TiaOpennessUmacOperations.SetEngineeringFunctionRightAttribute(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    fr,
                    args.Get("attributeName", null),
                    args.Get("value", null));
            }

            if (normalizedMethod == "tia.project.umac.device_function_rights.list")
            {
                EnsurePortalConnected();
                return TiaOpennessUmacOperations.ListDeviceFunctionRights(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.umac.device_function_rights.get")
            {
                EnsurePortalConnected();
                var fr = args.Get("functionRight", null) ?? args.Get("identifier", null);
                return TiaOpennessUmacOperations.GetDeviceFunctionRight(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    fr);
            }

            if (normalizedMethod == "tia.project.umac.device_function_rights.set")
            {
                EnsurePortalConnected();
                var fr = args.Get("functionRight", null) ?? args.Get("identifier", null);
                return TiaOpennessUmacOperations.SetDeviceFunctionRightAttribute(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    fr,
                    args.Get("attributeName", null),
                    args.Get("value", null));
            }

            if (normalizedMethod == "tia.project.umac.custom_device_function_rights.list")
            {
                EnsurePortalConnected();
                return TiaOpennessUmacOperations.ListCustomDeviceFunctionRights(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null));
            }

            if (normalizedMethod == "tia.project.umac.custom_device_function_right.get")
            {
                EnsurePortalConnected();
                var fr = args.Get("functionRight", null) ?? args.Get("identifier", null);
                return TiaOpennessUmacOperations.GetCustomDeviceFunctionRight(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    fr);
            }

            if (normalizedMethod == "tia.project.umac.custom_device_function_right.create")
            {
                EnsurePortalConnected();
                var fr = args.Get("functionRight", null) ?? args.Get("name", null);
                return TiaOpennessUmacOperations.CreateCustomDeviceFunctionRight(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    fr,
                    args.Get("group", null) ?? args.Get("category", null),
                    args.Get("comment", null));
            }

            if (normalizedMethod == "tia.project.umac.custom_device_function_right.set")
            {
                EnsurePortalConnected();
                var fr = args.Get("functionRight", null) ?? args.Get("identifier", null);
                return TiaOpennessUmacOperations.SetCustomDeviceFunctionRightAttribute(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    fr,
                    args.Get("attributeName", null),
                    args.Get("value", null));
            }

            if (normalizedMethod == "tia.project.umac.custom_device_function_right.delete")
            {
                EnsurePortalConnected();
                var fr = args.Get("functionRight", null) ?? args.Get("identifier", null);
                return TiaOpennessUmacOperations.DeleteCustomDeviceFunctionRight(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    fr);
            }

            if (normalizedMethod == "tia.project.umac.system_roles.list")
            {
                EnsurePortalConnected();
                return TiaOpennessUmacOperations.ListSystemRoles(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null));
            }

            if (normalizedMethod == "tia.project.umac.system_role.get")
            {
                EnsurePortalConnected();
                var rn = args.Get("role", null) ?? args.Get("roleName", null) ?? args.Get("name", null);
                return TiaOpennessUmacOperations.GetSystemRole(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    rn);
            }

            if (normalizedMethod == "tia.project.umac.custom_roles.list")
            {
                EnsurePortalConnected();
                return TiaOpennessUmacOperations.ListCustomRoles(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null));
            }

            if (normalizedMethod == "tia.project.umac.custom_role.get")
            {
                EnsurePortalConnected();
                var rn = args.Get("role", null) ?? args.Get("roleName", null) ?? args.Get("name", null);
                return TiaOpennessUmacOperations.GetCustomRole(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    rn);
            }

            if (normalizedMethod == "tia.project.umac.custom_role.create")
            {
                EnsurePortalConnected();
                var rn = args.Get("role", null) ?? args.Get("roleName", null) ?? args.Get("name", null);
                return TiaOpennessUmacOperations.CreateCustomRole(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    rn,
                    args.Get("comment", null));
            }

            if (normalizedMethod == "tia.project.umac.custom_role.set_name")
            {
                EnsurePortalConnected();
                var rn = args.Get("role", null) ?? args.Get("roleName", null) ?? args.Get("name", null);
                return TiaOpennessUmacOperations.SetCustomRoleName(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    rn,
                    args.Get("newName", null));
            }

            if (normalizedMethod == "tia.project.umac.custom_role.delete")
            {
                EnsurePortalConnected();
                var rn = args.Get("role", null) ?? args.Get("roleName", null) ?? args.Get("name", null);
                return TiaOpennessUmacOperations.DeleteCustomRole(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    rn);
            }

            if (normalizedMethod == "tia.project.umac.custom_role.device_function_right.assign")
            {
                EnsurePortalConnected();
                var fr = args.Get("functionRight", null) ?? args.Get("identifier", null);
                return TiaOpennessUmacOperations.AssignCustomRoleDeviceFunctionRight(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("role", null) ?? args.Get("roleName", null) ?? args.Get("name", null),
                    args.Get("device", null) ?? args.Get("deviceName", null),
                    fr);
            }

            if (normalizedMethod == "tia.project.umac.custom_role.device_function_right.unassign")
            {
                EnsurePortalConnected();
                var fr = args.Get("functionRight", null) ?? args.Get("identifier", null);
                return TiaOpennessUmacOperations.UnassignCustomRoleDeviceFunctionRight(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("role", null) ?? args.Get("roleName", null) ?? args.Get("name", null),
                    args.Get("device", null) ?? args.Get("deviceName", null),
                    fr);
            }

            if (normalizedMethod.StartsWith(TiaOpennessUmacOperations.CentralMethodPrefix, StringComparison.Ordinal))
            {
                EnsurePortalConnected();
                return TiaOpennessUmacOperations.DispatchCentral(normalizedMethod, args, _opennessAssembly, _tiaPortalInstance, _tiaPortalType);
            }

            if (normalizedMethod == "tia.project.umac.users.list")
            {
                EnsurePortalConnected();
                return TiaOpennessUmacOperations.ListProjectUsers(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null));
            }

            if (normalizedMethod == "tia.project.umac.user.get")
            {
                EnsurePortalConnected();
                var un = args.Get("user", null) ?? args.Get("userName", null);
                return TiaOpennessUmacOperations.GetProjectUser(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    un);
            }

            if (normalizedMethod == "tia.project.umac.protect")
            {
                EnsurePortalConnected();
                return TiaOpennessUmacOperations.ProtectProject(
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("user", null),
                    args.Get("password", null));
            }

            if (normalizedMethod == "tia.project.umac.user.add")
            {
                EnsurePortalConnected();
                var un = args.Get("user", null) ?? args.Get("userName", null) ?? args.Get("name", null);
                return TiaOpennessUmacOperations.CreateProjectUser(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    un,
                    args.Get("password", null));
            }

            if (normalizedMethod == "tia.project.umac.user.set")
            {
                EnsurePortalConnected();
                return TiaOpennessUmacOperations.SetProjectUser(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("user", null),
                    args.HasArgument("aliasName") ? args.Get("aliasName", string.Empty) ?? string.Empty : null,
                    args.AsBool("runtimeSessionTimeout"));
            }

            if (normalizedMethod == "tia.project.umac.user.remove")
            {
                EnsurePortalConnected();
                var un = args.Get("user", null) ?? args.Get("userName", null);
                return TiaOpennessUmacOperations.RemoveProjectUser(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    un);
            }

            if (normalizedMethod == "tia.project.umac.user.activate")
            {
                EnsurePortalConnected();
                var un = args.Get("user", null) ?? args.Get("userName", null);
                return TiaOpennessUmacOperations.ActivateProjectUser(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    un);
            }

            if (normalizedMethod == "tia.project.umac.user.deactivate")
            {
                EnsurePortalConnected();
                var un = args.Get("user", null) ?? args.Get("userName", null);
                return TiaOpennessUmacOperations.DeactivateProjectUser(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    un);
            }

            if (normalizedMethod == "tia.project.umac.user.roles.list")
            {
                EnsurePortalConnected();
                var un = args.Get("user", null) ?? args.Get("userName", null);
                return TiaOpennessUmacOperations.ListProjectUserRoles(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    un);
            }

            if (normalizedMethod == "tia.project.umac.user.role.assign")
            {
                EnsurePortalConnected();
                var un = args.Get("user", null) ?? args.Get("userName", null);
                var rn = args.Get("role", null) ?? args.Get("roleName", null);
                return TiaOpennessUmacOperations.AssignProjectUserRole(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    un,
                    rn);
            }

            if (normalizedMethod == "tia.project.umac.user.role.remove")
            {
                EnsurePortalConnected();
                var un = args.Get("user", null) ?? args.Get("userName", null);
                var rn = args.Get("role", null) ?? args.Get("roleName", null);
                return TiaOpennessUmacOperations.RemoveProjectUserRole(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    un,
                    rn);
            }

            if (normalizedMethod == "tia.project.umac.anonymous_user.get")
            {
                EnsurePortalConnected();
                return TiaOpennessUmacOperations.GetAnonymousUser(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null));
            }

            if (normalizedMethod == "tia.project.umac.anonymous_user.activate")
            {
                EnsurePortalConnected();
                return TiaOpennessUmacOperations.ActivateAnonymousUser(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null));
            }

            if (normalizedMethod == "tia.project.umac.anonymous_user.deactivate")
            {
                EnsurePortalConnected();
                return TiaOpennessUmacOperations.DeactivateAnonymousUser(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null));
            }

            if (normalizedMethod == "tia.project.umac.anonymous_user.roles.list")
            {
                EnsurePortalConnected();
                return TiaOpennessUmacOperations.ListAnonymousUserRoles(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null));
            }

            if (normalizedMethod == "tia.project.umac.anonymous_user.role.assign")
            {
                EnsurePortalConnected();
                var rn = args.Get("role", null) ?? args.Get("roleName", null);
                return TiaOpennessUmacOperations.AssignAnonymousUserRole(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    rn);
            }

            if (normalizedMethod == "tia.project.umac.anonymous_user.role.remove")
            {
                EnsurePortalConnected();
                var rn = args.Get("role", null) ?? args.Get("roleName", null);
                return TiaOpennessUmacOperations.RemoveAnonymousUserRole(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    rn);
            }

            if (normalizedMethod == "tia.project.password_policy.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPasswordPolicyOperations.GetPasswordPolicy(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null));
            }

            if (normalizedMethod == "tia.project.password_policy.set")
            {
                EnsurePortalConnected();
                return TiaOpennessPasswordPolicyOperations.SetPasswordPolicy(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args);
            }

            if (normalizedMethod == "tia.project.safety.offline_program.password.is_set")
            {
                EnsurePortalConnected();
                return TiaOpennessSafetyAdministrationOperations.IsSafetyOfflineProgramPasswordSet(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("safetyUnit", null));
            }

            if (normalizedMethod == "tia.project.safety.offline_program.password.set")
            {
                EnsurePortalConnected();
                return TiaOpennessSafetyAdministrationOperations.SetSafetyOfflineProgramPassword(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("safetyUnit", null),
                    args.Get("password", null));
            }

            if (normalizedMethod == "tia.project.safety.offline_program.password.revoke")
            {
                EnsurePortalConnected();
                return TiaOpennessSafetyAdministrationOperations.RevokeSafetyOfflineProgramPassword(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("safetyUnit", null),
                    args.Get("password", null));
            }

            if (normalizedMethod == "tia.project.safety.runtime_group.list")
            {
                EnsurePortalConnected();
                return TiaOpennessSafetyAdministrationOperations.ListSafetyRuntimeGroups(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("safetyUnit", null));
            }

            if (normalizedMethod == "tia.project.safety.runtime_group.create")
            {
                EnsurePortalConnected();
                return TiaOpennessSafetyAdministrationOperations.CreateSafetyRuntimeGroup(
                    _opennessAssembly, _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("mainSafetyBlock", null), args.Get("mainSafetyBlockInstanceDb", null));
            }

            if (normalizedMethod == "tia.project.safety.runtime_group.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessSafetyAdministrationOperations.DeleteSafetyRuntimeGroup(
                    _opennessAssembly, _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null));
            }

            if (normalizedMethod == "tia.project.safety.runtime_group.set")
            {
                EnsurePortalConnected();
                return TiaOpennessSafetyAdministrationOperations.SetSafetyRuntimeGroup(
                    _opennessAssembly, _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("name", null), args.Get("attributes", null));
            }

            if (normalizedMethod == "tia.project.safety.settings.get")
            {
                EnsurePortalConnected();
                return TiaOpennessSafetyAdministrationOperations.GetSafetySettings(
                    _opennessAssembly, _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null));
            }

            if (normalizedMethod == "tia.project.safety.settings.set")
            {
                EnsurePortalConnected();
                return TiaOpennessSafetyAdministrationOperations.SetSafetySettings(
                    _opennessAssembly, _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("attributes", null));
            }

            if (normalizedMethod == "tia.project.safety.signature.get")
            {
                EnsurePortalConnected();
                return TiaOpennessSafetyAdministrationOperations.GetSafetySignatures(
                    _opennessAssembly, _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("block", null));
            }

            if (normalizedMethod == "tia.project.safety.print")
            {
                EnsurePortalConnected();
                return TiaOpennessSafetyAdministrationOperations.PrintSafety(
                    _opennessAssembly, _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null),
                    args.Get("targetPath", null), args.Get("content", null), args.Get("layout", null));
            }

            if (normalizedMethod == "tia.project.safety.base_id.generate")
            {
                EnsurePortalConnected();
                return TiaOpennessSafetyAdministrationOperations.GenerateSafetyBaseId(
                    _opennessAssembly, _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null));
            }

            if (normalizedMethod == "tia.project.safety.global_settings.get")
            {
                EnsurePortalConnected();
                return TiaOpennessSafetyAdministrationOperations.GetSafetyGlobalSettings(_tiaPortalInstance);
            }

            if (normalizedMethod == "tia.project.safety.global_settings.set")
            {
                EnsurePortalConnected();
                return TiaOpennessSafetyAdministrationOperations.SetSafetyGlobalSettings(_tiaPortalInstance, args.Get("attributes", null));
            }
            if (normalizedMethod == "tia.project.safety.offline_program.session.is_logged_on")
            {
                EnsurePortalConnected();
                return TiaOpennessSafetyAdministrationOperations.IsLoggedOnToSafetyOfflineProgram(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("safetyUnit", null));
            }

            if (normalizedMethod == "tia.project.safety.offline_program.session.login")
            {
                EnsurePortalConnected();
                return TiaOpennessSafetyAdministrationOperations.LoginToSafetyOfflineProgram(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("safetyUnit", null),
                    args.Get("password", null));
            }

            if (normalizedMethod == "tia.project.safety.offline_program.session.logoff")
            {
                EnsurePortalConnected();
                return TiaOpennessSafetyAdministrationOperations.LogoffFromSafetyOfflineProgram(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("safetyUnit", null));
            }

            if (normalizedMethod == "tia.project.plc_master_secret.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcMasterSecretOperations.GetMasterSecretConfiguration(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null));
            }

            if (normalizedMethod == "tia.project.plc_master_secret.unprotect")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcMasterSecretOperations.UnprotectConfidentialPlcConfiguration(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.Get("password", null));
            }

            if (normalizedMethod == "tia.project.plc_master_secret.protect")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcMasterSecretOperations.ProtectConfidentialPlcConfiguration(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.Get("password", null));
            }

            if (normalizedMethod == "tia.project.plc_certificate.list")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcCertificateOperations.ListCertificates(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null));
            }

            if (normalizedMethod == "tia.project.plc_certificate.create")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcCertificateOperations.CreateCertificate(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.Get("usage", null),
                    args.Get("subjectCommonName", null),
                    args.Get("subjectAlternativeNamesJson", null),
                    args.Get("validUntil", null),
                    args.Get("signature", null));
            }

            if (normalizedMethod == "tia.project.plc_certificate.import")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcCertificateOperations.ImportCertificate(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.Get("certificatePath", null),
                    args.Get("password", null));
            }

            if (normalizedMethod == "tia.project.plc_certificate.export")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcCertificateOperations.ExportCertificate(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.Get("certificateId", null),
                    args.Get("targetPath", null));
            }

            if (normalizedMethod == "tia.project.plc_certificate.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcCertificateOperations.DeleteCertificate(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.Get("certificateId", null));
            }

            if (normalizedMethod == "tia.project.webserver_certificate.get")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcCertificateOperations.GetWebserverCertificate(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null));
            }

            if (normalizedMethod == "tia.project.webserver_certificate.assign")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcCertificateOperations.AssignWebserverCertificate(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.Get("certificateId", null));
            }

            if (normalizedMethod == "tia.project.webserver_certificate.unassign")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcCertificateOperations.UnassignWebserverCertificate(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null));
            }

            if (normalizedMethod == "tia.project.webserver_certificate.ensure")
            {
                EnsurePortalConnected();
                return TiaOpennessPlcCertificateOperations.EnsureWebserverCertificate(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.Get("subjectCommonName", null),
                    args.Get("subjectAlternativeNamesJson", null));
            }

            if (normalizedMethod == "tia.network.interfaces.discover")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkInterfacesDiscover(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null));
            }

            if (normalizedMethod == "tia.network.hmi_connection.integrate")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.HmiConnectionIntegrate(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("hmiDevice", null),
                    args.Get("plcDevice", null),
                    args.Get("connectionName", null),
                    args.Get("hmiInterfacePath", null),
                    args.Get("plcCpuPath", null),
                    args.Get("plcInterfacePath", null),
                    args.Get("communicationManagementOwnedBy", null),
                    args.AsBool("connectSubnet", true));
            }

            if (normalizedMethod == "tia.network.hmi_connection.management_discover")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.HmiConnectionManagementDiscover(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("hmiDevice", null));
            }

            if (normalizedMethod == "tia.network.interfaces.get")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkInterfacesGet(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null));
            }

            if (normalizedMethod == "tia.network.node.get_attributes")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkNodeGetAttributes(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.AsInt("nodeIndex"));
            }

            if (normalizedMethod == "tia.network.node.set_attributes")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkNodeSetAttributes(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.AsInt("nodeIndex"),
                    args.Get("attributesJson", null) ?? args.Get("json", null) ?? args.Get("attributes", null));
            }

            if (normalizedMethod == "tia.network.node.list_attribute_infos")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkNodeListAttributeInfos(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.AsInt("nodeIndex"));
            }

            if (normalizedMethod == "tia.network.subnet.list")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkSubnetList(
                    _opennessAssembly, _tiaPortalInstance, _tiaPortalType, args.Get("path", null));
            }

            if (normalizedMethod == "tia.network.subnet.get")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkSubnetGet(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("subnet", null) ?? args.Get("subnetNameOrIndex", null) ?? args.Get("name", null));
            }

            if (normalizedMethod == "tia.network.subnet.create")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkSubnetCreate(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("subnetType", null) ?? args.Get("type", null),
                    args.Get("subnetName", null));
            }

            if (normalizedMethod == "tia.network.subnet.set_name")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkSubnetSetName(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("subnet", null) ?? args.Get("subnetNameOrIndex", null),
                    args.Get("newName", null) ?? args.Get("toName", null));
            }

            if (normalizedMethod == "tia.network.subnet.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkSubnetDelete(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("subnet", null) ?? args.Get("subnetNameOrIndex", null));
            }

            if (normalizedMethod == "tia.network.node.connect_to_subnet")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkNodeConnectToSubnet(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.AsInt("nodeIndex"),
                    args.Get("subnet", null) ?? args.Get("subnetNameOrIndex", null));
            }

            if (normalizedMethod == "tia.network.node.disconnect_from_subnet")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkNodeDisconnectFromSubnet(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.AsInt("nodeIndex"));
            }

            if (normalizedMethod == "tia.network.node.create_and_connect_to_subnet")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkNodeCreateAndConnectToSubnet(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.AsInt("nodeIndex"),
                    args.Get("subnetType", null) ?? args.Get("type", null),
                    args.Get("subnetName", null));
            }

            if (normalizedMethod == "tia.network.ports.discover")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkPortsDiscover(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null));
            }

            if (normalizedMethod == "tia.network.port.connect_to_port")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkPortConnectToPort(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("deviceA", null) ?? args.Get("device1", null),
                    args.Get("deviceItemPathA", null) ?? args.Get("deviceItemPath1", null),
                    args.Get("deviceB", null) ?? args.Get("device2", null),
                    args.Get("deviceItemPathB", null) ?? args.Get("deviceItemPath2", null));
            }

            if (normalizedMethod == "tia.network.port.disconnect")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkPortDisconnect(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null));
            }

            if (normalizedMethod == "tia.network.iosystem.create")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkIoSystemCreate(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.AsInt("nodeIndex"),
                    args.Get("ioSystemName", null) ?? args.Get("ioSystem", null));
            }

            if (normalizedMethod == "tia.network.iosystem.delete")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkIoSystemDelete(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.AsInt("nodeIndex"),
                    args.Get("ioSystem", null) ?? args.Get("ioSystemName", null));
            }

            if (normalizedMethod == "tia.network.iosystem.get")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkIoSystemGet(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.AsInt("nodeIndex"),
                    args.Get("ioSystem", null) ?? args.Get("ioSystemName", null));
            }

            if (normalizedMethod == "tia.network.iosystem.list")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkIoSystemList(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.AsInt("nodeIndex"));
            }

            if (normalizedMethod == "tia.network.io.attributes.get")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkIoAttributesGet(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("deviceItemPath", null),
                    args.AsInt("nodeIndex"),
                    args.Get("target", null),
                    args.AsInt("index"),
                    args.Get("ioSystem", null),
                    args.Get("attributeNames", null));
            }

            if (normalizedMethod == "tia.network.io.attributes.set")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkIoAttributesSet(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null),
                    args.Get("deviceItemPath", null),
                    args.AsInt("nodeIndex"),
                    args.Get("target", null),
                    args.AsInt("index"),
                    args.Get("ioSystem", null),
                    args.Get("attributesJson", null));
            }

            if (normalizedMethod == "tia.network.iosystem.set_name")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkIoSystemSetName(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.AsInt("nodeIndex"),
                    args.Get("ioSystem", null) ?? args.Get("ioSystemName", null),
                    args.Get("newName", null) ?? args.Get("toName", null));
            }

            if (normalizedMethod == "tia.network.io.connect_to_io_system")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkIoConnectToIoSystem(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.AsInt("nodeIndex"),
                    args.Get("targetDevice", null) ?? args.Get("controllerDevice", null),
                    args.Get("targetDeviceItemPath", null),
                    args.AsInt("targetNodeIndex"),
                    args.Get("ioSystem", null) ?? args.Get("ioSystemName", null));
            }

            if (normalizedMethod == "tia.network.provision.preview")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkProvisionPreview(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("controllerDevice", null),
                    args.Get("controllerDeviceItemPath", null),
                    args.Get("subnet", null),
                    args.Get("ioSystem", null),
                    args.Get("deviceFilter", null),
                    args.Get("groupFilter", null),
                    args.Get("devicesJson", null),
                    args.Get("startAddress", null),
                    args.Get("subnetMask", null),
                    args.Get("defaultGateway", null),
                    args.AsBool("skipExisting"));
            }

            if (normalizedMethod == "tia.network.provision.apply")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkProvisionApply(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("controllerDevice", null),
                    args.Get("controllerDeviceItemPath", null),
                    args.Get("subnet", null),
                    args.Get("ioSystem", null),
                    args.Get("deviceFilter", null),
                    args.Get("groupFilter", null),
                    args.Get("devicesJson", null),
                    args.Get("startAddress", null),
                    args.Get("subnetMask", null),
                    args.Get("defaultGateway", null),
                    args.AsBool("skipExisting"));
            }

            if (normalizedMethod == "tia.network.provision.status")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkProvisionStatus(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("deviceFilter", null),
                    args.Get("groupFilter", null),
                    args.Get("devicesJson", null));
            }

            if (normalizedMethod == "tia.network.provision.set_pn_device_numbers")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkProvisionSetPnDeviceNumbers(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("deviceFilter", null),
                    args.Get("groupFilter", null),
                    args.Get("devicesJson", null),
                    args.AsBool("pnDeviceNumberFromIpOctet"));
            }

            if (normalizedMethod == "tia.network.io.disconnect")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkIoDisconnect(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.AsInt("nodeIndex"));
            }

            if (normalizedMethod == "tia.network.node.set_profinet_name")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkNodeSetProfinetName(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.AsInt("nodeIndex"),
                    args.Get("profinetName", null) ?? args.Get("value", null) ?? args.Get("profinet", null));
            }

            if (normalizedMethod == "tia.network.node.set_profinet_device_number")
            {
                EnsurePortalConnected();
                var pn = args.AsInt("pnDeviceNumber") ?? args.AsInt("value");
                if (!pn.HasValue)
                {
                    throw new ArgumentException("Missing or invalid args.pnDeviceNumber (or value).");
                }

                return TiaOpennessNetworkOperations.NetworkNodeSetProfinetDeviceNumber(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.AsInt("nodeIndex"),
                    pn.Value);
            }

            if (normalizedMethod == "tia.network.node.set_ipv4")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkNodeSetIpv4(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.AsInt("nodeIndex"),
                    args.Get("address", null) ?? args.Get("ip", null),
                    args.Get("subnetMask", null) ?? args.Get("mask", null),
                    args.Get("defaultGateway", null) ?? args.Get("gateway", null));
            }

            if (normalizedMethod == "tia.network.interface.set_item_name")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkInterfaceSetItemName(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null),
                    args.Get("newName", null) ?? args.Get("toName", null));
            }

            if (normalizedMethod == "tia.network.validate")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkValidate(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null));
            }

            if (normalizedMethod == "tia.network.explain")
            {
                EnsurePortalConnected();
                return TiaOpennessNetworkOperations.NetworkExplain(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType,
                    args.Get("path", null),
                    args.Get("device", null) ?? args.Get("name", null),
                    args.Get("deviceItemPath", null));
            }

            if (normalizedMethod == "tia.instance.list")
            {
                EnsureBridgeReady();
                var processes = InvokeTiaProcessList();
                return new
                {
                    items = processes,
                    count = processes.Count,
                    sessionGuidance = BuildSessionGuidance(processes.Count, null)
                };
            }

            if (normalizedMethod == "tia.instance.info")
            {
                return BuildInstanceInfo();
            }

            if (normalizedMethod == "tia.instance.attach")
            {
                EnsureBridgeReady();
                var processId = args.AsInt("processId");
                if (!processId.HasValue || processId.Value <= 0)
                {
                    throw new ArgumentException("Missing or invalid args.processId.");
                }

                var timeoutMs = args.AsInt("timeoutMs") ?? 5000;
                if (timeoutMs <= 0)
                {
                    timeoutMs = 5000;
                }

                AttachToProcess(processId.Value, timeoutMs);
                TrackAttachedProcess("attach");
                return BuildInstanceInfo();
            }

            if (normalizedMethod == "tia.instance.start")
            {
                EnsureBridgeReady();
                var withUiRaw = args.Get("withUserInterface", "true");
                var withUi = !string.Equals(withUiRaw, "false", StringComparison.OrdinalIgnoreCase);
                StartNewPortalInstance(withUi);
                TrackAttachedProcess("start");
                return BuildInstanceInfo();
            }

            if (normalizedMethod == "tia.instance.disconnect")
            {
                DisconnectPortalSessionCore();
                ClearTrackedProcess(suppressAutoAttach: true);
                return new { disconnected = true };
            }

            if (normalizedMethod == "tia.instance.terminate")
            {
                var force = args.AsBool("force");
                if (!_ownedByBridge && !force)
                {
                    throw new InvalidOperationException("Terminate denied: attached foreign instance requires args.force=true.");
                }

                var targetProcessId = args.AsInt("processId") ?? _attachedProcessId;
                var ownedProcess = _ownedByBridge && targetProcessId == _attachedProcessId;
                DisconnectPortalSessionCore();
                ClearTrackedProcess(suppressAutoAttach: true);

                if (targetProcessId.HasValue && force)
                {
                    TryKillProcess(targetProcessId.Value);
                }
                else if (targetProcessId.HasValue && ownedProcess && !WaitForProcessExit(targetProcessId.Value, OwnedTerminateGrace))
                {
                    // Disposing a started TiaPortal does not close TIA while a project is open:
                    // the server started this process, so it ends it.
                    TryKillProcess(targetProcessId.Value);
                }

                return new
                {
                    terminated = true,
                    processId = targetProcessId
                };
            }

            throw new InvalidOperationException("Unknown method: " + normalizedMethod);
        }

        private void DisconnectCore()
        {
            StopMonitoring();
            DisconnectPortalSessionCore();
            lock (_sync)
            {
                _tiaPortalType = null;
                _opennessAssembly = null;
                _activeDllPath = null;
            }

            StopOpennessDialogWatcher();
            WriteLog("Bridge shutdown complete.");
            SetState(TiaConnectionState.Disconnected);
        }

        /// <param name="keepModelCache">
        /// True for idle detach: cached SimaticML models stay valid because entries are checked against the object's
        /// modification stamp and the same TIA process is re-attached.
        /// </param>
        private void DisconnectPortalSessionCore(bool keepModelCache = false)
        {
            DetachConfirmationHandler();

            lock (_sync)
            {
                if (_tiaPortalInstance is IDisposable disposable)
                {
                    disposable.Dispose();
                }

                _tiaPortalInstance = null;
                _ownedByBridge = false;
                _attachedProcessId = null;
                _portalMode = null;
                _cachedOpenProjectCount = null;
            }

            ClearTrackedProcess(suppressAutoAttach: false);
            if (!keepModelCache)
            {
                SimaticMlModelCache.Shared.ClearScope(_cacheScope);
            }

            WriteLog("Disconnected from TIA Portal session.");
        }

        private void SetState(TiaConnectionState state)
        {
            lock (_sync)
            {
                _connectionState = state;
            }

            ConnectionStateChanged?.Invoke(this, state);
        }

        private void WriteLog(string message)
        {
            LogReceived?.Invoke(this, "[" + DateTime.Now.ToString("HH:mm:ss") + "] " + message);
        }

        private void EnsureBridgeReady()
        {
            if (ConnectionState != TiaConnectionState.Connected || _opennessAssembly == null || _tiaPortalType == null)
            {
                throw new InvalidOperationException("Bridge is not connected.");
            }
        }

        /// <summary>
        /// Ensures a live TIA session: resets a session whose process exited, re-attaches to the process released by idle
        /// detach, and otherwise attaches automatically when exactly one suitable TIA Portal process runs
        /// (see <see cref="TiaAutoAttachPolicy"/>).
        /// </summary>
        private void EnsurePortalConnected()
        {
            EnsureBridgeReady();
            var lost = DetectSessionLoss();
            if (_tiaPortalInstance != null || TryReattachAfterIdleDetach())
            {
                return;
            }

            if (PinnedProcessId.HasValue)
            {
                // A routed session belongs to one TIA process: it re-attaches only to that process, never to another one.
                EnsurePinnedProcessAttached(lost);
                return;
            }

            if (TryAutoAttach(out var reason))
            {
                if (lost)
                {
                    TiaMcpCallContext.AddNotice("The previous TIA session was lost (process exited); re-attached automatically.");
                }

                return;
            }

            if (lost)
            {
                throw new TiaMcpException(
                    McpErrorCodes.SessionLost,
                    "The attached TIA Portal process exited. " + reason);
            }

            throw new TiaMcpException(
                McpErrorCodes.NotConnected,
                "Bridge is not connected to an active TIA Portal session. "
                + "Call TiaInstance(list), then TiaInstance(attach) with processId from that list (or TiaInstance(start)). "
                + "Use TiaInstance(info) to verify sessionConnected. " + reason);
        }

        /// <summary>
        /// Session/bridge state. <paramref name="live"/> (STA only) refreshes the open project count and TIA process
        /// list via Openness and caches them; a snapshot (any thread) reports the cached values with <c>snapshot: true</c>.
        /// </summary>
        private object BuildInstanceInfo(bool live = true)
        {
            var options = _connectOptions ?? TiaConnectOptions.FromEnvironmentOrDefault();
            var tools = McpToolRegistry.Tools;
            var operationCount = 0;
            foreach (var tool in tools)
            {
                operationCount += tool.Operations.Length;
            }

            int? openProjectCount;
            int runningProcessCount;
            if (live)
            {
                DetectSessionLoss();
                openProjectCount = IsPortalConnected ? TryGetOpenProjectCount() : null;
                RefreshStatusProjects();
                runningProcessCount = IsBridgeReady ? InvokeTiaProcessList().Count : 0;
                lock (_sync)
                {
                    _cachedOpenProjectCount = openProjectCount;
                    _cachedRunningProcessCount = runningProcessCount;
                }
            }
            else
            {
                lock (_sync)
                {
                    openProjectCount = IsPortalConnected ? _cachedOpenProjectCount : null;
                    runningProcessCount = _cachedRunningProcessCount;
                }
            }

            var staStartedUtc = _sta.CurrentWorkStartedUtc;
            return new
            {
                snapshot = !live,
                staBusy = !_sta.IsIdle && !_sta.IsCurrentThread,
                staCurrentMethod = _sta.IsCurrentThread ? null : _sta.CurrentWorkName,
                staCurrentElapsedMs = _sta.IsCurrentThread || !staStartedUtc.HasValue
                    ? (long?)null
                    : (long)(DateTime.UtcNow - staStartedUtc.Value).TotalMilliseconds,
                staQueueDepth = _sta.PendingCount,
                state = ConnectionState.ToString(),
                tiaVersion = TiaOpennessInstallPaths.LoadedInstallation?.VersionLabel,
                installedTiaVersions = InstalledTiaVersionLabels(),
                activeDll = ActiveDllPath,
                bridgeReady = IsBridgeReady,
                sessionConnected = IsPortalConnected,
                sessionHealth = SessionHealth,
                attachedBy = _attachedBy,
                lastSessionLoss = LastSessionLossInfo,
                autoAttach = new { enabled = AutoAttachEnabled, suppressed = _autoAttachSuppressed },
                idleDetach = IdleDetachStatus,
                hangWatch = _hangWatchdog?.GetStatus() ?? new { enabled = false },
                logDirectory = DiagnosticsLogDirectory,
                processId = AttachedProcessId,
                ownedByBridge = IsPortalOwnedByBridge,
                mode = PortalMode,
                sessionGuidance = BuildSessionGuidance(runningProcessCount, openProjectCount),
                openProjectCount,
                opennessGroupMember = TiaOpennessGroup.ForCurrentProcess.IsMember,
                opennessGroupGuidance = TiaOpennessGroup.ForCurrentProcess.Guidance,
                opennessAccessDialogWatcherActive = _opennessDialogWatcher != null,
                opennessAccessDialogAutoConfirm = options.GetEffectiveOpennessAccessDialogAction() != TiaOpennessAccessDialogAction.None,
                opennessAccessDialogAutoDismissPaused = TiaOpennessAccessDialogHandler.IsAutoDismissPaused,
                opennessAccessDialogPendingSince = TiaOpennessAccessDialogHandler.PendingDialogSinceUtc?.ToString("o", CultureInfo.InvariantCulture),
                confirmationHandlerAttached = _confirmationHandler.IsAttached,
                confirmationAutoAcknowledge = options.GetEffectiveConfirmationAutoAcknowledge(),
                confirmationPreferredResult = options.GetEffectiveConfirmationPreferredResult(),
                confirmationEventsHandled = _confirmationHandler.EventsHandled,
                mcpToolCount = tools.Count,
                mcpOperationCount = operationCount,
                tiaStatus = TiaStatusJson(GetTiaStatus())
            };
        }

        private static string[] InstalledTiaVersionLabels()
        {
            var installations = TiaOpennessInstallPaths.GetInstalledInstallations();
            var labels = new string[installations.Count];
            for (var i = 0; i < labels.Length; i++)
            {
                labels[i] = installations[i].VersionLabel;
            }

            return labels;
        }

        private string BuildSessionGuidance(int runningProcessCount, int? openProjectCount)
        {
            var pendingDialog = OpennessDialogPendingGuidance();
            if (pendingDialog != null)
            {
                return pendingDialog;
            }

            if (!IsBridgeReady)
            {
                return "Openness not loaded (bridgeReady false). Fix ConnectAsync / Siemens.Engineering DLL in TiaMcpXE.UI, then retry.";
            }

            if (IsPortalConnected)
            {
                if (openProjectCount == 0)
                {
                    return "Session attached; no open projects (openProjectCount 0). Reuse this instance for create/open workflows.";
                }

                if (openProjectCount.HasValue)
                {
                    return "Session attached; openProjectCount " + openProjectCount.Value
                        + ". Reuse when suitable; otherwise TiaInstance(list), attach another process, or TiaInstance(start).";
                }

                return "Session attached. Use TiaProject(list) for open projects; disconnect or terminate when the workflow ends.";
            }

            if (SessionHealth == "idleDetached")
            {
                return "Session released after inactivity (idle detach); the next call that needs TIA re-attaches to the same process automatically.";
            }

            if (runningProcessCount == 0)
            {
                return "No TIA session. TiaInstance(start) with UI (default) unless headless is explicitly requested.";
            }

            return "No TIA session. TiaInstance(list), then attach a matching mode process and TiaProject(list) to reuse empty "
                + "instances before TiaInstance(start). UI default unless headless requested.";
        }

        private int? TryGetOpenProjectCount()
        {
            if (!IsPortalConnected || _opennessAssembly == null || _tiaPortalInstance == null || _tiaPortalType == null)
            {
                return null;
            }

            try
            {
                var result = TiaOpennessProjectOperations.ListOpenProjects(
                    _opennessAssembly,
                    _tiaPortalInstance,
                    _tiaPortalType);
                var countProperty = result.GetType().GetProperty("count");
                if (countProperty == null)
                {
                    return null;
                }

                return Convert.ToInt32(countProperty.GetValue(result));
            }
            catch
            {
                return null;
            }
        }

        private static string BuildProcessSuggestedAction(string mode)
        {
            if (string.Equals(mode, "WithUserInterface", StringComparison.OrdinalIgnoreCase))
            {
                return "attachForUiReuseCheck: attach, then TiaProject(list); reuse when count is 0 before start.";
            }

            if (string.Equals(mode, "WithoutUserInterface", StringComparison.OrdinalIgnoreCase))
            {
                return "attachForHeadlessReuseCheck: attach only when headless requested; then TiaProject(list).";
            }

            return "attachThenTiaProjectListForReuse: attach, then TiaProject(list) before start.";
        }

        private List<object> InvokeTiaProcessList()
        {
            var results = new List<object>();
            foreach (var (processId, mode) in ListTiaProcesses())
            {
                results.Add(new
                {
                    processId = (int?)processId,
                    mode,
                    suggestedAction = BuildProcessSuggestedAction(mode)
                });
            }

            return results;
        }

        private void AttachToProcess(int processId, int timeoutMs)
        {
            var getProcess = _tiaPortalType.GetMethod("GetProcess", BindingFlags.Public | BindingFlags.Static, null, new[] { typeof(int), typeof(int) }, null);
            if (getProcess == null)
            {
                throw new InvalidOperationException("TiaPortal.GetProcess(int, int) is not available in loaded Openness assembly.");
            }

            var processHandle = getProcess.Invoke(null, new object[] { processId, timeoutMs });
            if (processHandle == null)
            {
                throw new InvalidOperationException("Requested TIA process was not found.");
            }

            var attachMethod = processHandle.GetType().GetMethod("Attach", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
            if (attachMethod == null)
            {
                throw new InvalidOperationException("Attach() is not available on TIA process handle.");
            }

            if (_tiaPortalInstance is IDisposable disposable)
            {
                disposable.Dispose();
            }

            _tiaPortalInstance = attachMethod.Invoke(processHandle, null);
            _ownedByBridge = false;
            _attachedProcessId = processId;
            _portalMode = "Attach";
            SetState(TiaConnectionState.Connected);
            AttachConfirmationHandlerToPortal();
            WriteLog("Attached to TIA process " + processId + ".");
        }

        /// <summary>
        /// Starts of TIA Portal share this gate; the access test takes it exclusively while its Openness dialog waits for
        /// the user, because that pause holds back the dialogs of every newly started TIA Portal process.
        /// </summary>
        private static readonly ReaderWriterLockSlim PortalStartGate = new ReaderWriterLockSlim(LockRecursionPolicy.NoRecursion);

        private void StartNewPortalInstance(bool withUi)
        {
            if (!PortalStartGate.TryEnterReadLock(0))
            {
                WriteLog("Waiting for the Openness access test to finish before starting TIA Portal.");
                PortalStartGate.EnterReadLock();
            }

            try
            {
                StartNewPortalInstanceCore(withUi);
            }
            finally
            {
                PortalStartGate.ExitReadLock();
            }
        }

        private void StartNewPortalInstanceCore(bool withUi)
        {
            var modeType = _opennessAssembly.GetType("Siemens.Engineering.TiaPortalMode", true);
            var modeName = withUi ? "WithUserInterface" : "WithoutUserInterface";
            var modeValue = Enum.Parse(modeType, modeName);

            if (_tiaPortalInstance is IDisposable disposable)
            {
                disposable.Dispose();
            }

            _tiaPortalInstance = Activator.CreateInstance(_tiaPortalType, modeValue);
            _ownedByBridge = true;
            _attachedProcessId = TryGetCurrentProcessId();
            _portalMode = modeName;
            SetState(TiaConnectionState.Connected);
            AttachConfirmationHandlerToPortal();
            WriteLog("Started new TIA instance (" + modeName + ").");
        }

        private int? TryGetCurrentProcessId()
        {
            if (_tiaPortalInstance == null)
            {
                return null;
            }

            // Openness exposes TiaPortal.GetCurrentProcess; older builds may offer a Process property.
            var getCurrentProcess = _tiaPortalInstance.GetType().GetMethod("GetCurrentProcess", BindingFlags.Public | BindingFlags.Instance, null, Type.EmptyTypes, null);
            var processObject = getCurrentProcess?.Invoke(_tiaPortalInstance, null)
                ?? _tiaPortalInstance.GetType().GetProperty("Process", BindingFlags.Public | BindingFlags.Instance)?.GetValue(_tiaPortalInstance, null);
            if (processObject == null)
            {
                return null;
            }

            var idProperty = processObject.GetType().GetProperty("Id", BindingFlags.Public | BindingFlags.Instance);
            if (idProperty == null)
            {
                return null;
            }

            var idValue = idProperty.GetValue(processObject, null);
            if (idValue is int processId)
            {
                return processId;
            }

            return null;
        }

        private static int? GetIntProperty(Type type, object instance, string propertyName)
        {
            var property = type.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
            if (property == null)
            {
                return null;
            }

            var value = property.GetValue(instance, null);
            if (value is int intValue)
            {
                return intValue;
            }

            return null;
        }

        private static string GetStringProperty(Type type, object instance, string propertyName)
        {
            var property = type.GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
            var value = property?.GetValue(instance, null);
            return value?.ToString();
        }

        private static readonly TimeSpan OwnedTerminateGrace = TimeSpan.FromSeconds(10);

        /// <summary>True when <paramref name="processId"/> has exited (or is gone) within <paramref name="timeout"/>.</summary>
        private static bool WaitForProcessExit(int processId, TimeSpan timeout)
        {
            try
            {
                using (var process = Process.GetProcessById(processId))
                {
                    return process.WaitForExit((int)timeout.TotalMilliseconds);
                }
            }
            catch (ArgumentException)
            {
                return true;
            }
            catch (InvalidOperationException)
            {
                return true;
            }
        }

        private void TryKillProcess(int processId)
        {
            try
            {
                var process = Process.GetProcessById(processId);
                if (!ProcessLiveness.HasExited(process))
                {
                    process.Kill();
                    process.WaitForExit(5000);
                }

                WriteLog("Force-killed process " + processId + ".");
            }
            catch (Exception ex)
            {
                throw new InvalidOperationException("Force terminate failed for process " + processId + ": " + ex.Message, ex);
            }
        }

        private void StartOrReplaceOpennessDialogWatcher(TiaConnectOptions options)
        {
            StopOpennessDialogWatcher();
            if (_sharedDialogWatcher != null)
            {
                // Routed sessions share the router's watcher: one scanner per process, never two clicking one dialog.
                _opennessDialogWatcher = _sharedDialogWatcher;
                return;
            }

            _opennessDialogWatcher = TiaOpennessAccessDialogHandler.StartBackgroundWatcher(
                options,
                msg => WriteLog(msg));
        }

        private void StopOpennessDialogWatcher()
        {
            if (_sharedDialogWatcher != null && ReferenceEquals(_opennessDialogWatcher, _sharedDialogWatcher))
            {
                _opennessDialogWatcher = null;
                return;
            }

            try
            {
                _opennessDialogWatcher?.Dispose();
            }
            catch
            {
                // ignored
            }

            _opennessDialogWatcher = null;
        }

        private void AttachConfirmationHandlerToPortal()
        {
            if (_tiaPortalInstance == null || _opennessAssembly == null)
            {
                return;
            }

            var options = _connectOptions ?? TiaConnectOptions.FromEnvironmentOrDefault();
            _confirmationHandler.Attach(_tiaPortalInstance, _opennessAssembly, options, WriteLog);
        }

        private void DetachConfirmationHandler()
        {
            _confirmationHandler.Detach();
        }

        /// <summary>True for connect/open methods that may surface the Siemens "Openness Zugriff" dialog.</summary>
        /// <summary>Selects an open global library: <c>library</c>, <c>libraryPath</c>, <c>path</c> to the .al* file, or <c>name</c>.</summary>
        private static string ResolveGlobalLibraryKey(StringLookupArgs args, bool required)
        {
            var k = args.Get("library", null) ?? args.Get("libraryPath", null) ?? args.Get("path", null) ?? args.Get("name", null);
            if (required && string.IsNullOrWhiteSpace(k))
            {
                throw new ArgumentException("Set args.library, args.path (library file), or args.name for the open global library.");
            }

            return k;
        }

        private static bool IsDialogTriggeringMethod(string method)
        {
            if (string.IsNullOrWhiteSpace(method))
            {
                return false;
            }

            switch (method.Trim().ToLowerInvariant())
            {
                case "tia.instance.start":
                case "tia.instance.attach":
                case "tia.project.open":
                case "tia.project.create":
                case "tia.project.retrieve":
                case "tia.library.open":
                case "tia.library.create":
                case "tia.library.retrieve":
                case "tia.library.type.export":
                case "tia.library.type.create_from_document":
                case "tia.library.master_copy.instantiate":
                case "tia.library.master_copy.create_from_device":
                case "tia.library.master_copy.create":
                case "tia.library.update_project":
                case "tia.library.master_copy.delete":
                case "tia.library.harmonize":
                case "tia.library.update":
                case "tia.library.compare":
                case "tia.project.library.harmonize":
                case "tia.project.library.cleanup":
                case "tia.project.library.type.export":
                case "tia.project.library.type.create_from_document":
                case "tia.project.library.type.create_from_block":
                case "tia.project.library.type.create_from_version":
                case "tia.project.library.master_copy.create":
                case "tia.project.library.master_copy.instantiate":
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>
        /// Guidance while the TIA Portal "Openness access" dialog waits for the user, else null. Outside development mode
        /// the user always answers it; the waiting attach cannot be cancelled through Openness and continues once the
        /// dialog is answered. A short grace period hides the moment the development watcher needs to confirm it.
        /// </summary>
        public static string OpennessDialogPendingGuidance()
        {
            var since = TiaOpennessAccessDialogHandler.PendingDialogSinceUtc;
            if (!since.HasValue || DateTime.UtcNow - since.Value < OpennessDialogPendingGrace)
            {
                return null;
            }

            return "TIA Portal shows the \"Openness access\" dialog (since " + since.Value.ToString("o", CultureInfo.InvariantCulture)
                + ") and waits for the user to grant TiaMcpXE access. Tell the user to answer it in TIA Portal with \"Yes to all\" "
                + "(or \"Yes\"); the waiting call continues afterwards. Do not repeat or queue more calls until it is answered."
                + (TiaOpennessAccessDialogHandler.IsAutoDismissPaused
                    ? " The automatic confirmation is paused while the Openness access test in the TiaMcpXE window waits for the user."
                    : string.Empty);
        }

        private static readonly TimeSpan OpennessDialogPendingGrace = TimeSpan.FromSeconds(2);

        private void NotifyOpennessDialogActivityStart()
        {
            var watcher = _opennessDialogWatcher;
            if (watcher != null)
            {
                TiaOpennessAccessDialogHandler.NotifyActivityStart(watcher);
            }
        }

        private void NotifyOpennessDialogActivityEnd()
        {
            var watcher = _opennessDialogWatcher;
            if (watcher != null)
            {
                TiaOpennessAccessDialogHandler.NotifyActivityEnd(watcher);
            }
        }

        /// <summary>When <c>cloneTypeFromDevice</c> is set, type name is ignored by <see cref="TiaOpennessDeviceOperations.CreateDevice"/>; otherwise resolves deviceType, typeIdentifier, or orderNumber+firmware.</summary>
        private static string ResolveDeviceTypeNameForCreate(StringLookupArgs args)
        {
            if (!string.IsNullOrWhiteSpace(args.Get("cloneTypeFromDevice", null)))
            {
                return null;
            }

            var dt = args.Get("deviceType", null) ?? args.Get("typeIdentifier", null);
            if (!string.IsNullOrWhiteSpace(dt))
            {
                return dt;
            }

            var order = args.Get("orderNumber", null) ?? args.Get("orderMlfb", null);
            if (string.IsNullOrWhiteSpace(order))
            {
                return null;
            }

            var fw = args.Get("firmwareVersion", null) ?? args.Get("firmware", null);
            return BuildOrderNumberTypeFromOrderAndFirmware(order, fw);
        }

        private static List<string> ParseFirmwareTryListArg(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
            {
                return null;
            }

            var list = new List<string>();
            foreach (var p in raw.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!string.IsNullOrWhiteSpace(p))
                {
                    list.Add(p.Trim());
                }
            }

            return list.Count == 0 ? null : list;
        }

        private object CreateDeviceWithOrderFirmwareProbes(StringLookupArgs args, string newName, IReadOnlyList<string> probeFirmwares)
        {
            var path = args.Get("path", null);
            var order = (args.Get("orderNumber", null) ?? args.Get("orderMlfb", null))?.Trim();
            if (string.IsNullOrEmpty(order))
            {
                throw new ArgumentException("firmwareTryList requires orderNumber (or orderMlfb).");
            }

            var sequence = new List<string>();
            var baseFw = args.Get("firmwareVersion", null) ?? args.Get("firmware", null);
            if (!string.IsNullOrWhiteSpace(baseFw))
            {
                sequence.Add(baseFw.Trim());
            }

            for (var i = 0; i < probeFirmwares.Count; i++)
            {
                var s = (probeFirmwares[i] ?? string.Empty).Trim();
                if (s.Length == 0)
                {
                    continue;
                }

                if (IndexOfSequenceIgnoreCase(sequence, s) >= 0)
                {
                    continue;
                }

                sequence.Add(s);
            }

            if (sequence.Count == 0)
            {
                throw new ArgumentException("firmwareTryList produced no valid firmware values.");
            }

            DeviceCreateFailureException lastFailure = null;
            var outcomes = new List<string>();
            for (var i = 0; i < sequence.Count; i++)
            {
                var fw = sequence[i];
                string typeName;
                try
                {
                    typeName = BuildOrderNumberTypeFromOrderAndFirmware(order, fw);
                }
                catch (ArgumentException ex)
                {
                    outcomes.Add(FormatFirmwareProbeOutcome(fw, null, ex.Message));
                    continue;
                }

                if (string.IsNullOrEmpty(typeName))
                {
                    outcomes.Add(FormatFirmwareProbeOutcome(fw, null, "no type identifier could be built"));
                    continue;
                }

                try
                {
                    var result = TiaOpennessDeviceOperations.CreateDevice(
                        _tiaPortalInstance,
                        _tiaPortalType,
                        path,
                        null,
                        typeName,
                        newName,
                        args.Get("parentGroup", null),
                        null,
                        args.Get("deviceItem", null));
                    return AugmentCreateResultObject(result, fw, sequence);
                }
                catch (DeviceCreateFailureException ex)
                {
                    lastFailure = ex;
                    outcomes.Add(FormatFirmwareProbeOutcome(
                        fw,
                        ex.AttemptedTypeIdentifier ?? typeName,
                        ex.Code == "HARDWARE_TYPE_NOT_IN_CATALOG" ? "not in the installed hardware catalog" : ex.Message));
                }
            }

            var summary = "firmwareTryList: no candidate could be created for " + order + ". Tried: " + string.Join("; ", outcomes) + ".";
            if (lastFailure != null)
            {
                throw new DeviceCreateFailureException(
                    summary + " List the installed firmware variants with TiaDeviceItem(moduleTypeSearch).",
                    lastFailure.Code,
                    lastFailure.AttemptedTypeIdentifier,
                    lastFailure.PossibleCauses,
                    lastFailure);
            }

            throw new ArgumentException(summary);
        }

        /// <summary>One <c>firmwareTryList</c> attempt as <c>firmware (typeIdentifier): reason</c>.</summary>
        internal static string FormatFirmwareProbeOutcome(string firmware, string typeIdentifier, string reason)
        {
            var label = string.IsNullOrEmpty(typeIdentifier) ? firmware : firmware + " (" + typeIdentifier + ")";
            var text = (reason ?? string.Empty).Replace("\r", " ").Replace("\n", " ").Trim();
            while (text.Contains("  "))
            {
                text = text.Replace("  ", " ");
            }

            return label + ": " + (text.Length > 240 ? text.Substring(0, 240) + "…" : text);
        }

        private static int IndexOfSequenceIgnoreCase(List<string> sequence, string value)
        {
            for (var j = 0; j < sequence.Count; j++)
            {
                if (string.Equals(sequence[j], value, StringComparison.OrdinalIgnoreCase))
                {
                    return j;
                }
            }

            return -1;
        }

        internal static object AugmentCreateResultObject(
            object innerResult,
            string firmwareVersionUsed,
            IReadOnlyList<string> candidatesTried)
        {
            if (innerResult == null)
            {
                return new
                {
                    created = true,
                    firmwareProbed = true,
                    firmwareVersionUsed,
                    candidatesTried = string.Join(", ", candidatesTried),
                    firmwareProbeNote = "first matching firmware in the sequence; if multiple article generations exist, confirm the correct MLFB in the TIA catalog."
                };
            }

            // Keep every field of the create result (headItemName, softwareKind, securityPrerequisites, ...): the CPU notice
            // points to securityPrerequisites, which the probe path dropped (reference run).
            var result = new Dictionary<string, object>(StringComparer.Ordinal);
            if (innerResult is IDictionary<string, object> map)
            {
                foreach (var entry in map)
                {
                    result[entry.Key] = entry.Value;
                }
            }
            else
            {
                foreach (var property in innerResult.GetType().GetProperties())
                {
                    if (property.GetIndexParameters().Length == 0)
                    {
                        result[property.Name] = property.GetValue(innerResult);
                    }
                }
            }

            if (!result.ContainsKey("created") || result["created"] == null)
            {
                result["created"] = true;
            }

            result["firmwareProbed"] = true;
            result["firmwareVersionUsed"] = firmwareVersionUsed;
            result["candidatesTried"] = string.Join(", ", candidatesTried);
            result["firmwareProbeNote"] = "first matching firmware in the sequence; if multiple article generations exist, confirm the correct MLFB in the TIA catalog.";
            return result;
        }

        private static string BuildOrderNumberTypeFromOrderAndFirmware(string order, string firmware)
        {
            var o = (order ?? string.Empty).Trim();
            if (o.StartsWith("OrderNumber:", StringComparison.OrdinalIgnoreCase))
            {
                o = o.Substring("OrderNumber:".Length);
            }

            o = o.Replace(" ", string.Empty).Replace("\t", string.Empty);
            if (o.Length == 0)
            {
                return null;
            }

            if (o.IndexOf('/') >= 0)
            {
                return "OrderNumber:" + o;
            }

            var f = (firmware ?? string.Empty).Trim();
            if (f.StartsWith("V", StringComparison.OrdinalIgnoreCase) && f.Length > 1)
            {
                f = f.Substring(1);
            }

            f = f.Trim();
            if (f.Length == 0)
            {
                throw new ArgumentException(
                    "firmwareVersion (or firmware) is required when using orderNumber without a version segment; or pass a full deviceType like OrderNumber:6ES7515-2AM01-0AB0/V2.8.");
            }

            // Simatic HMI (6AV…) Unified/Comfort: catalog uses image version like /21.0.0.0, not /V21.0.0.0 (S7-CPU style).
            if (IsMlfbSimaticHmiOrPanel(o))
            {
                return "OrderNumber:" + o + "/" + f;
            }

            return "OrderNumber:" + o + "/V" + f;
        }

        private static bool IsMlfbSimaticHmiOrPanel(string o)
        {
            if (string.IsNullOrEmpty(o) || o.Length < 4)
            {
                return false;
            }

            return o.StartsWith("6AV1", StringComparison.OrdinalIgnoreCase)
                || o.StartsWith("6AV2", StringComparison.OrdinalIgnoreCase)
                || o.StartsWith("6AV6", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>includeTexts "raw" reads alarm texts with their stored markup (parameter fields) instead of plain text.</summary>
        /// <summary>TiaPlcSoftware(crossReferenceList) for block, type and tagTable.</summary>
        private object PlcCrossReferenceList(StringLookupArgs args, string objectKind)
        {
            EnsurePortalConnected();
            return TiaOpennessPlcSoftwareOperations.CrossReferenceListPlc(
                _tiaPortalInstance,
                _tiaPortalType,
                args.Get("path", null),
                args.Get("device", null),
                objectKind,
                args.Get("name", null),
                args.Get("groupPath", null),
                args.Get("tagName", null),
                args.Get("filter", null),
                args.Get("nameFilter", null),
                args.Get("tagNames", null),
                args.AsBool("withPartners", false));
        }

        /// <summary>
        /// TiaHmiUnified(validate) and TiaHmiUnified(crossReferenceList) for one bridge segment; the selector keys
        /// (name, screenName, tagTable, tagName, scope) and filter are read here.
        /// </summary>
        private object HmiUnifiedCheck(StringLookupArgs args, string segment, bool validate)
        {
            EnsurePortalConnected();
            var selector = new TiaOpennessHmiUnifiedOperations.HmiObjectSelector
            {
                Name = args.Get("name", null),
                ScreenName = args.Get("screenName", null),
                TagTable = args.Get("tagTable", null),
                TagName = args.Get("tagName", null),
                Scope = args.Get("scope", null)
            };
            return validate
                ? TiaOpennessHmiUnifiedOperations.ValidateObject(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null), segment, selector)
                : TiaOpennessHmiUnifiedOperations.CrossReferenceListObject(
                    _tiaPortalInstance, _tiaPortalType, args.Get("path", null), args.Get("device", null), segment, selector,
                    args.Get("filter", null));
        }

        private static bool IsRawTexts(StringLookupArgs args)
        {
            return string.Equals(args.Get("includeTexts", null)?.Trim(), "raw", StringComparison.OrdinalIgnoreCase);
        }

        private static bool ParseOptionalBool(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            if (bool.TryParse(value.Trim(), out var b))
            {
                return b;
            }

            if (string.Equals(value.Trim(), "1", StringComparison.Ordinal))
            {
                return true;
            }

            if (string.Equals(value.Trim(), "0", StringComparison.Ordinal))
            {
                return false;
            }

            throw new ArgumentException("Invalid boolean value: " + value);
        }
    }
}
