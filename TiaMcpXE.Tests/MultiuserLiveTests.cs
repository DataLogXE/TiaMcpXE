// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// TiaMultiuser against a real project server, read-only: server list, server projects, lock state and sessions in a
    /// TIA Portal without user interface started by the real worker. Configured by environment variables, never by files in
    /// the repository: <c>TIAMCPXE_MULTIUSER_SERVER</c> (alias or host:port of a connection that exists in TIA Portal and
    /// has a stored login), <c>TIAMCPXE_MULTIUSER_PROJECT</c> (a server project) and optionally
    /// <c>TIAMCPXE_MULTIUSER_VERSIONS</c> (e.g. V21;V20). Inconclusive without them.
    /// </summary>
    [TestClass]
    public sealed class MultiuserLiveTests
    {
        [TestMethod]
        public async Task ReadsServerProjectsLockStateAndSessionsInEveryConfiguredVersion()
        {
            var server = Environment.GetEnvironmentVariable("TIAMCPXE_MULTIUSER_SERVER");
            var project = Environment.GetEnvironmentVariable("TIAMCPXE_MULTIUSER_PROJECT");
            if (string.IsNullOrWhiteSpace(server) || string.IsNullOrWhiteSpace(project))
            {
                Assert.Inconclusive("Set TIAMCPXE_MULTIUSER_SERVER and TIAMCPXE_MULTIUSER_PROJECT to test against a project server.");
            }

            var configuration = AppContext.BaseDirectory.IndexOf(@"\Release\", StringComparison.OrdinalIgnoreCase) >= 0 ? "Release" : "Debug";
            var exe = Path.Combine(RepositorySource.RepositoryRoot, "TiaMcpXE.Worker", "bin", configuration, "net48", "TiaMcpXE.Worker.exe");
            if (!File.Exists(exe))
            {
                Assert.Inconclusive("Worker not built: " + exe);
            }

            var wanted = (Environment.GetEnvironmentVariable("TIAMCPXE_MULTIUSER_VERSIONS") ?? string.Empty)
                .Split(new[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries).Select(v => v.Trim()).ToList();
            var installations = TiaOpennessInstallPaths.GetInstalledInstallations()
                .Where(i => wanted.Count == 0 || wanted.Contains(i.VersionLabel, StringComparer.OrdinalIgnoreCase))
                .ToList();
            if (installations.Count == 0)
            {
                Assert.Inconclusive("No matching TIA Portal with Openness installed.");
            }

            foreach (var installation in installations)
            {
                using (var connection = await WorkerConnection.StartAsync(new WorkerStartInfo
                {
                    ExecutablePath = exe,
                    OpennessDllPath = installation.EntryAssemblyPath,
                    Environment = new Dictionary<string, string> { ["TIA_OPENNESS_NO_AUTO_DISMISS"] = "1" }
                }, CancellationToken.None))
                {
                    int? tiaPid = null;
                    try
                    {
                        await connection.CallAsync("tia.instance.start", new Dictionary<string, string> { ["withUserInterface"] = "false" }, CancellationToken.None);
                        tiaPid = connection.LastState.AttachedProcessId;

                        var servers = (JsonElement)await connection.CallAsync("tia.multiuser.server.list", null, CancellationToken.None);
                        Trace.WriteLine(installation.VersionLabel + " servers: " + servers.GetProperty("count").GetInt32());
                        Assert.IsTrue(servers.GetProperty("servers").EnumerateArray().Any(s => s.GetProperty("local").GetBoolean()),
                            installation.VersionLabel + ": the local project server is listed.");

                        var args = new Dictionary<string, string> { ["server"] = server, ["serverProject"] = project };
                        var projects = (JsonElement)await connection.CallAsync("tia.multiuser.project.list", new Dictionary<string, string> { ["server"] = server }, CancellationToken.None);
                        Assert.IsTrue(projects.GetProperty("serverProjects").EnumerateArray().Any(p => string.Equals(p.GetProperty("name").GetString(), project, StringComparison.OrdinalIgnoreCase)),
                            installation.VersionLabel + ": " + project + " is on the server.");

                        var lockState = (JsonElement)await connection.CallAsync("tia.multiuser.lock.get", args, CancellationToken.None);
                        Trace.WriteLine(installation.VersionLabel + " locked: " + lockState.GetProperty("isLocked").GetBoolean());

                        var sessions = (JsonElement)await connection.CallAsync("tia.multiuser.session.list", args, CancellationToken.None);
                        Trace.WriteLine(installation.VersionLabel + " sessions: " + sessions.GetProperty("count").GetInt32());

                        if (installation.MajorVersion >= 20)
                        {
                            await connection.CallAsync("tia.multiuser.group.list", new Dictionary<string, string> { ["server"] = server }, CancellationToken.None);
                        }
                        else
                        {
                            var refused = await Assert.ThrowsExceptionAsync<TiaMcpException>(() =>
                                connection.CallAsync("tia.multiuser.group.list", new Dictionary<string, string> { ["server"] = server }, CancellationToken.None));
                            Assert.AreEqual(McpErrorCodes.NotSupportedInVersion, refused.Code);
                        }
                    }
                    finally
                    {
                        await connection.ShutdownAsync(false, TimeSpan.FromSeconds(30));
                        if (tiaPid.HasValue)
                        {
                            try
                            {
                                using (var tia = Process.GetProcessById(tiaPid.Value))
                                {
                                    if (!tia.WaitForExit(30000))
                                    {
                                        tia.Kill();
                                    }
                                }
                            }
                            catch (ArgumentException)
                            {
                                // Already gone.
                            }
                        }
                    }
                }
            }
        }
    }
}
