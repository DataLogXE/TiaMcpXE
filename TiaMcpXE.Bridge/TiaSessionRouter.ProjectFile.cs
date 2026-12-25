// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Router partial: TiaProjectFile. The host reads project files itself, without a TIA session; the router only tells
    /// whether one of the TIA Portal instances has the project open, reads ProjectBase.IsModified through an existing
    /// session and saves on request (saveFirst). It never attaches or binds for this tool.
    /// </summary>
    public sealed partial class TiaSessionRouter
    {
        /// <summary>Wait for TiaProject(list) of the instance that has the project open; a busy TIA Portal must not block the read.</summary>
        private static readonly TimeSpan ProjectFileStateTimeout = TimeSpan.FromSeconds(8);

        private readonly TiaProjectFileOperations _projectFile = new TiaProjectFileOperations();

        private async Task<object> ExecuteProjectFileAsync(
            string method,
            StringLookupArgs args,
            ClientState state,
            ITiaCallObserver observer,
            CancellationToken cancellationToken)
        {
            observer?.OnStarted();
            try
            {
                return await _projectFile.ExecuteAsync(
                    method,
                    args,
                    new ProjectFileHost(this, state, observer),
                    observer as ITiaCallContextSink,
                    cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                observer?.OnCompleted();
            }
        }

        /// <summary>TiaPlcOnline: answered by the host through the OfflineReader process; no TIA session takes part.</summary>
        private async Task<object> ExecutePlcOnlineAsync(
            string method,
            StringLookupArgs args,
            ITiaCallObserver observer,
            CancellationToken cancellationToken)
        {
            observer?.OnStarted();
            try
            {
                return await new TiaPlcOnlineOperations(_projectFile.Reader)
                    .ExecuteAsync(method, args, observer as ITiaCallContextSink, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                observer?.OnCompleted();
            }
        }

        /// <summary>TiaStep7Project: answered by the host through the OfflineReader process; no TIA session takes part.</summary>
        private async Task<object> ExecuteStep7ProjectAsync(
            string method,
            StringLookupArgs args,
            ITiaCallObserver observer,
            CancellationToken cancellationToken)
        {
            observer?.OnStarted();
            try
            {
                return await new TiaStep7ProjectOperations(_projectFile.Reader)
                    .ExecuteAsync(method, args, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                observer?.OnCompleted();
            }
        }

        /// <summary>The session of a TIA Portal process when this server has one that is attached; null otherwise.</summary>
        private SessionEntry TryGetAttachedSession(int processId)
        {
            lock (_gate)
            {
                return _sessions.TryGetValue(processId, out var entry)
                       && entry.Bridge != null
                       && entry.Ready.Task.Status == TaskStatus.RanToCompletion
                    ? entry
                    : null;
            }
        }

        /// <summary>items[] of TiaProject(list) of a session; null when the instance did not answer in time.</summary>
        private async Task<JsonElement?> TryListProjectsAsync(SessionEntry entry, ITiaCallObserver observer, CancellationToken cancellationToken)
        {
            using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                var listTask = entry.Bridge.ExecuteMcpInstanceMethodAsync("tia.project.list", null, timeout.Token, new NoticeForwarder(observer));
                var first = await Task.WhenAny(listTask, Task.Delay(ProjectFileStateTimeout, timeout.Token)).ConfigureAwait(false);
                if (first != listTask)
                {
                    // Takes the queued list call out of the queue of the instance, or lets a running one end unobserved.
                    timeout.Cancel();
                    _ = listTask.ContinueWith(t => _ = t.Exception, TaskContinuationOptions.OnlyOnFaulted);
                    cancellationToken.ThrowIfCancellationRequested();
                    return null;
                }

                timeout.Cancel();
                var list = (JsonElement)Materialize(await listTask.ConfigureAwait(false));
                return list.ValueKind == JsonValueKind.Object && list.TryGetProperty("items", out var items) && items.ValueKind == JsonValueKind.Array
                    ? items
                    : (JsonElement?)null;
            }
        }

        private static bool SameDirectory(string projectFilePath, string projectDirectory)
        {
            if (string.IsNullOrWhiteSpace(projectFilePath))
            {
                return false;
            }

            try
            {
                var directory = Path.GetDirectoryName(Path.GetFullPath(projectFilePath));
                return directory != null
                    && string.Equals(
                        directory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        projectDirectory.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar),
                        StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException || ex is NotSupportedException || ex is PathTooLongException)
            {
                return false;
            }
        }

        private sealed class ProjectFileHost : ITiaProjectFileHost
        {
            private readonly TiaSessionRouter _router;
            private readonly ClientState _state;
            private readonly ITiaCallObserver _observer;

            public ProjectFileHost(TiaSessionRouter router, ClientState state, ITiaCallObserver observer)
            {
                _router = router;
                _state = state;
                _observer = observer;
            }

            public async Task<TiaProjectFileOpenState> FindOpenProjectAsync(string projectDirectory, CancellationToken cancellationToken)
            {
                List<TiaProcessSnapshot> processes;
                try
                {
                    processes = await _router.ListProcessSnapshotsAsync(cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is TiaMcpException || ex is InvalidOperationException)
                {
                    // Without Openness (not installed, bridge not ready) no instance can be asked; the file is read as it is.
                    _router.Log("TiaProjectFile: the TIA Portal processes could not be listed: " + ex.Message);
                    return null;
                }

                var process = processes.FirstOrDefault(p => SameDirectory(p.ProjectPath, projectDirectory));
                if (process == null)
                {
                    return null;
                }

                var open = new TiaProjectFileOpenState
                {
                    ProcessId = process.ProcessId,
                    Version = process.Version,
                    ProjectPath = process.ProjectPath
                };
                var entry = _router.TryGetAttachedSession(process.ProcessId);
                if (entry == null)
                {
                    open.Note = "this server has no session with that instance; TiaInstance(attach) with processId " + process.ProcessId + " makes it known";
                    return open;
                }

                open.SessionAttached = true;
                JsonElement? items;
                try
                {
                    items = await _router.TryListProjectsAsync(entry, _observer, cancellationToken).ConfigureAwait(false);
                }
                catch (Exception ex) when (!(ex is OperationCanceledException))
                {
                    _router.Log("TiaProjectFile: unsaved changes of TIA Portal process " + process.ProcessId + " could not be read: " + ex.Message);
                    open.Note = "the instance did not report its projects: " + ex.Message;
                    return open;
                }

                if (items == null)
                {
                    open.Note = "TIA Portal is busy and did not answer within " + (int)ProjectFileStateTimeout.TotalSeconds + " s";
                    return open;
                }

                foreach (var item in items.Value.EnumerateArray())
                {
                    if (item.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.String
                        && SameDirectory(path.GetString(), projectDirectory)
                        && item.TryGetProperty("unsavedChanges", out var unsaved))
                    {
                        open.ProjectPath = path.GetString();
                        open.UnsavedChanges = unsaved.ValueKind == JsonValueKind.True
                            ? true
                            : unsaved.ValueKind == JsonValueKind.False ? false : (bool?)null;
                    }
                }

                if (open.UnsavedChanges == null)
                {
                    open.Note = "TIA Portal does not report it for this project";
                }

                return open;
            }

            public async Task SaveAsync(TiaProjectFileOpenState open, CancellationToken cancellationToken)
            {
                var entry = _router.TryGetAttachedSession(open.ProcessId);
                if (entry == null)
                {
                    throw new TiaMcpException(
                        McpErrorCodes.SessionLost,
                        "The session with TIA Portal process " + open.ProcessId + " ended before the project could be saved. Nothing was read.",
                        McpErrorMapper.StaticHints[McpErrorCodes.SessionLost]);
                }

                // Saving writes: another client's write lease on the instance refuses it.
                _router.CheckLease(entry, _state, "tia.project.save");
                await entry.Bridge.ExecuteMcpInstanceMethodAsync(
                    "tia.project.save",
                    new Dictionary<string, string> { ["path"] = open.ProjectPath },
                    cancellationToken,
                    new NoticeForwarder(_observer)).ConfigureAwait(false);
            }

            public async Task<string> TryGetBoundProjectPathAsync(CancellationToken cancellationToken)
            {
                int? bound;
                lock (_router._gate)
                {
                    bound = _state.Bound;
                }

                var entry = bound.HasValue ? _router.TryGetAttachedSession(bound.Value) : null;
                if (entry == null)
                {
                    return null;
                }

                var items = await _router.TryListProjectsAsync(entry, _observer, cancellationToken).ConfigureAwait(false);
                if (items == null || items.Value.GetArrayLength() != 1)
                {
                    return null;
                }

                var only = items.Value[0];
                return only.TryGetProperty("path", out var path) && path.ValueKind == JsonValueKind.String ? path.GetString() : null;
            }
        }
    }
}
