// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class MultiuserOperationsTests
    {
        [TestMethod]
        public void ServerAddress_ParsesStoredAndClientForms()
        {
            var stored = MultiuserServerAddress.Parse("https://Server.Example/");
            Assert.AreEqual("https", stored.Scheme);
            Assert.AreEqual("server.example", stored.Host);
            Assert.IsNull(stored.Port);
            Assert.IsFalse(stored.IsLocal);

            var withPort = MultiuserServerAddress.Parse(" server.example:8735 ");
            Assert.AreEqual("server.example", withPort.Host);
            Assert.AreEqual(8735, withPort.Port);
            Assert.IsNull(withPort.Scheme);

            Assert.IsTrue(MultiuserServerAddress.Parse("net.tcp://localhost/").IsLocal);
            Assert.IsTrue(MultiuserServerAddress.Parse("net.tcp://localhost:9137/").IsLocal);
            Assert.IsTrue(MultiuserServerAddress.Parse("http://127.0.0.1:8735").IsLocal);
        }

        [TestMethod]
        public void MatchServers_PrefersAliasThenHostAndPort()
        {
            var servers = new List<(string Server, string Alias, string Host, int Port)>
            {
                ("a", "ProjectServer1", "https://server.example/", 8735),
                ("b", "ProjectServer2", "https://server.example/", 9000),
                ("local", "Local Project Server", "net.tcp://localhost/", 9337)
            };

            CollectionAssert.AreEqual(new[] { "a" }, TiaOpennessMultiuserOperations.MatchServers(servers, "projectserver1"));
            CollectionAssert.AreEqual(new[] { "b" }, TiaOpennessMultiuserOperations.MatchServers(servers, "server.example:9000"));
            CollectionAssert.AreEqual(new[] { "a", "b" }, TiaOpennessMultiuserOperations.MatchServers(servers, "https://server.example"));
            Assert.AreEqual(0, TiaOpennessMultiuserOperations.MatchServers(servers, "other.example").Count);
        }

        [TestMethod]
        public void SessionFile_ReadsIdProjectServerAndMode()
        {
            var file = MultiuserSessionFile.Parse("<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n<WorkspaceAddress id=\"3\" projectName=\"Pump\" "
                + "projectId=\"00000000-0000-0000-0000-000000000000\" serverUri=\"musrv:ProjectServer1\" isExclusive=\"true\" />");
            Assert.AreEqual(3, file.SessionId);
            Assert.AreEqual("Pump", file.ProjectName);
            Assert.AreEqual("ProjectServer1", file.ServerAlias);
            Assert.IsTrue(file.IsExclusive);
        }

        [TestMethod]
        public void SessionKind_FollowsTheProjectFolderAndTheSessionFile()
        {
            Func<string, MultiuserSessionFile> exclusive = _ => MultiuserSessionFile.Parse("<WorkspaceAddress id=\"1\" isExclusive=\"true\" />");
            Func<string, MultiuserSessionFile> multiuser = _ => MultiuserSessionFile.Parse("<WorkspaceAddress id=\"1\" isExclusive=\"false\" />");
            Assert.AreEqual("localSession", TiaOpennessMultiuserOperations.KindFromPath(@"C:\S\MU\LS\Pump.amc21", multiuser));
            Assert.AreEqual("serverProject", TiaOpennessMultiuserOperations.KindFromPath(@"C:\S\MU\SV\Pump.amc21", multiuser));
            Assert.AreEqual("exclusiveSession", TiaOpennessMultiuserOperations.KindFromPath(@"C:\S\EX\SV\Pump.amc21", exclusive));
            Assert.AreEqual("unknown", TiaOpennessMultiuserOperations.KindFromPath(@"C:\P\Pump\Pump.ap21", multiuser));
            Assert.AreEqual(@"C:\S\MU", TiaOpennessMultiuserOperations.SessionFolderOfProjectPath(@"C:\S\MU\LS\Pump.amc21"));
            Assert.IsNull(TiaOpennessMultiuserOperations.SessionFolderOfProjectPath(@"C:\P\Pump\Pump.ap21"));
        }

        [TestMethod]
        public void NormalizeSessionFolder_AcceptsFolderAlsFileAndProjectFile()
        {
            Assert.AreEqual(@"C:\S\MU", TiaOpennessMultiuserOperations.NormalizeSessionFolder(@"C:\S\MU\"));
            Assert.AreEqual(@"C:\S\MU", TiaOpennessMultiuserOperations.NormalizeSessionFolder(@"C:\S\MU\MU.als21"));
            Assert.AreEqual(@"C:\S\MU", TiaOpennessMultiuserOperations.NormalizeSessionFolder("\"C:\\S\\MU\\SV\\Pump.amc20\""));
        }

        [TestMethod]
        public void Arguments_DefaultToHttpsMultiuserAndValidatePorts()
        {
            Assert.AreEqual("Https", TiaOpennessMultiuserOperations.ParseProtocol(null, null));
            Assert.AreEqual("Http", TiaOpennessMultiuserOperations.ParseProtocol(null, "http"));
            Assert.AreEqual("Http", TiaOpennessMultiuserOperations.ParseProtocol("HTTP", "https"));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessMultiuserOperations.ParseProtocol("ftp", null));
            Assert.AreEqual("Multiuser", TiaOpennessMultiuserOperations.ParseMode(null));
            Assert.AreEqual("Exclusive", TiaOpennessMultiuserOperations.ParseMode(" exclusive "));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessMultiuserOperations.ParseMode("shared"));
            Assert.AreEqual(8735, TiaOpennessMultiuserOperations.ParsePort("8735"));
            Assert.IsNull(TiaOpennessMultiuserOperations.ParsePort(" "));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessMultiuserOperations.ParsePort("70000"));
        }

        [TestMethod]
        public void Classify_MapsTheMultiuserMessagesOfTiaPortal()
        {
            Assert.AreEqual(McpErrorCodes.MultiuserLoginRequired, TiaOpennessMultiuserOperations.Classify(
                "Cannot display the list of server projects. Try logging in to the project server with valid login information.").Code);
            Assert.AreEqual(McpErrorCodes.MultiuserServerUnreachable, TiaOpennessMultiuserOperations.Classify(
                "Cannot display the list of server projects. The server cannot be reached at this time.").Code);
            Assert.AreEqual(McpErrorCodes.MultiuserProjectLocked, TiaOpennessMultiuserOperations.Classify(
                "Cannot acquire the lock for the server project. The server project is already locked.").Code);
            Assert.AreEqual(McpErrorCodes.MultiuserServerProjectNotOpen, TiaOpennessMultiuserOperations.Classify(
                "Unable to commit and close the server project. Server project not opened. Please ensure that the server project is open.").Code);
            Assert.AreEqual(McpErrorCodes.MultiuserNotMarkable, TiaOpennessMultiuserOperations.Classify(
                "Unable to Mark Object(s) Invalid object. Browsable to mark should not be null").Code);
            Assert.AreEqual(McpErrorCodes.OperationNotSupported, TiaOpennessMultiuserOperations.Classify(
                "Cannot save the local session. Saving is not supported in the server project.").Code);
            Assert.AreEqual(McpErrorCodes.ProjectInUse, TiaOpennessMultiuserOperations.Classify(
                "Unable to open session 'C:\\S\\MU'. Another session is already open.").Code);
            Assert.AreEqual(McpErrorCodes.OpennessError, TiaOpennessMultiuserOperations.Classify("Something else.").Code);
        }

        [TestMethod]
        public void MapError_KeepsTheTiaMessageAndAddsTheAction()
        {
            var mapped = (TiaMcpException)TiaOpennessMultiuserOperations.MapError(
                new InvalidOperationException("Error when calling method.\r\n\r\nThe server cannot be reached at this time."), "GetServerProjects");
            Assert.AreEqual(McpErrorCodes.MultiuserServerUnreachable, mapped.Code);
            StringAssert.StartsWith(mapped.Message, "GetServerProjects failed: Error when calling method. The server cannot be reached");
        }

        [TestMethod]
        public void ObjectSelector_ParsesSingleObjectsAndArrays()
        {
            var tag = MultiuserObjectSelector.Create("TAG", "Start", null, null, "Motor tags");
            Assert.AreEqual("tag", tag.Kind);
            Assert.AreEqual("tag Motor tags/Start", tag.Describe());
            Assert.ThrowsException<ArgumentException>(() => MultiuserObjectSelector.Create("tag", "Start", null, null, null));
            Assert.ThrowsException<ArgumentException>(() => MultiuserObjectSelector.Create("block", " ", null, null, null));
            Assert.ThrowsException<ArgumentException>(() => MultiuserObjectSelector.Create("screen", "Main", null, null, null));
            Assert.AreEqual("device PLC_1", MultiuserObjectSelector.Create("device", null, "PLC_1", null, null).Describe());

            var list = MultiuserObjectSelector.ParseArray(
                "[{\"objectType\":\"block\",\"name\":\"FC_Pump\"},{\"objectType\":\"type\",\"name\":\"UDT_Pump\",\"device\":\"PLC_2\"}]", "PLC_1");
            Assert.AreEqual(2, list.Count);
            Assert.AreEqual("block FC_Pump (PLC_1)", list[0].Describe());
            Assert.AreEqual("type UDT_Pump (PLC_2)", list[1].Describe());
            Assert.ThrowsException<ArgumentException>(() => MultiuserObjectSelector.ParseArray("[]", null));
            Assert.ThrowsException<ArgumentException>(() => MultiuserObjectSelector.ParseArray("{\"objectType\":\"block\"}", null));
        }

        [TestMethod]
        public void AllowedProjectServers_ChecksHostAndPortAndAllowsTheLocalServer()
        {
            try
            {
                Assert.IsTrue(AllowedProjectServers.IsValidEntry("server.example"));
                Assert.IsTrue(AllowedProjectServers.IsValidEntry("server.example:8735"));
                Assert.IsFalse(AllowedProjectServers.IsValidEntry("https://server.example"));
                Assert.IsFalse(AllowedProjectServers.IsValidEntry("server.example:x"));
                Assert.IsFalse(AllowedProjectServers.IsValidEntry("server example"));

                AllowedProjectServers.SetAllowed(new string[0], new string[0]);
                AllowedProjectServers.Refuse(MultiuserServerAddress.LocalMarker, "Commit");
                AllowedProjectServers.Refuse(MultiuserServerAddress.LocalMarker, "Listing the sessions", ProjectServerAccess.Read);
                var none = Assert.ThrowsException<TiaMcpException>(() => AllowedProjectServers.Refuse("server.example:8735", "Commit"));
                Assert.AreEqual(McpErrorCodes.PermissionDenied, none.Code);
                Assert.ThrowsException<TiaMcpException>(() => AllowedProjectServers.Refuse(null, "Commit"));
                Assert.ThrowsException<TiaMcpException>(() => AllowedProjectServers.Refuse("ProjectServer1", "Commit"));

                AllowedProjectServers.SetAllowed(new[] { "Server.Example", "read.example" }, new[] { "Server.Example", "other.example:9000", "not valid" });
                CollectionAssert.AreEqual(new[] { "server.example", "read.example" }, AllowedProjectServers.Allowed.ToArray());
                CollectionAssert.AreEqual(new[] { "server.example", "other.example:9000" }, AllowedProjectServers.AllowedWrite.ToArray());
                AllowedProjectServers.Refuse("server.example:8735", "Commit");
                AllowedProjectServers.Refuse("read.example:8735", "Listing the sessions", ProjectServerAccess.Read);
                var readOnly = Assert.ThrowsException<TiaMcpException>(() => AllowedProjectServers.Refuse("read.example:8735", "Commit"));
                StringAssert.Contains(readOnly.Message, "Write");
                Assert.ThrowsException<TiaMcpException>(
                    () => AllowedProjectServers.Refuse("other.example:9000", "Listing the sessions", ProjectServerAccess.Read));
                AllowedProjectServers.Refuse("other.example:9000", "Commit");
                Assert.ThrowsException<TiaMcpException>(() => AllowedProjectServers.Refuse("other.example:8735", "Commit"));
                Assert.IsTrue(AllowedProjectServers.IsAllowed("https://server.example/", 1234));
                Assert.IsFalse(AllowedProjectServers.IsAllowed("read.example", 8735, ProjectServerAccess.Write));

                AllowedProjectServers.Refuse(MultiuserServerAddress.LocalMarker, "Deleting an exclusive session", ProjectServerAccess.Write);

                // Only Read and Write: no operation deletes data on the server, so there is no Delete tick.
                CollectionAssert.AreEqual(new[] { "Read", "Write" }, Enum.GetNames(typeof(ProjectServerAccess)));
                Assert.IsNull(typeof(WorkerMessage).GetProperty("AllowedDeleteProjectServers"));
                Assert.IsTrue(AllowedProjectServers.IsAllowed("net.tcp://localhost/", 9337));
            }
            finally
            {
                AllowedProjectServers.SetAllowed(new string[0], new string[0]);
            }
        }

        [TestMethod]
        public void SessionFolder_DecisionIsTriState()
        {
            Assert.IsNull(MultiuserSessionFolder.ParseDecision(null));
            Assert.IsNull(MultiuserSessionFolder.ParseDecision(" "));
            Assert.AreEqual(true, MultiuserSessionFolder.ParseDecision("true"));
            Assert.AreEqual(true, MultiuserSessionFolder.ParseDecision("Yes"));
            Assert.AreEqual(false, MultiuserSessionFolder.ParseDecision("false"));
            Assert.AreEqual(false, MultiuserSessionFolder.ParseDecision("0"));
            Assert.ThrowsException<ArgumentException>(() => MultiuserSessionFolder.ParseDecision("maybe"));

            var question = MultiuserSessionFolder.DecisionRequired("TiaMultiuser(sessionDelete)", @"C:\Sessions\Pump_LS", exclusive: false);
            Assert.AreEqual(McpErrorCodes.UserDecisionRequired, question.Code);
            StringAssert.Contains(question.Message, "cannot be connected to the server again");
            StringAssert.Contains(question.Hint, "deleteLocalFolder true");
        }

        [TestMethod]
        public void SessionFolder_ValidatesAndDeletesOnlyTheSessionFolder()
        {
            var root = Path.Combine(Path.GetTempPath(), "TiaMcpXE-SessionFolder-" + Guid.NewGuid().ToString("N"));
            var session = Path.Combine(root, "Pump_LS");
            var outside = Path.Combine(root, "Outside");
            try
            {
                Directory.CreateDirectory(Path.Combine(session, "LS", "System"));
                Directory.CreateDirectory(Path.Combine(session, "SV"));
                Directory.CreateDirectory(outside);
                File.WriteAllText(Path.Combine(outside, "keep.txt"), "keep");
                File.WriteAllText(Path.Combine(session, "LS", "System", "data.bin"), new string('x', 1000));
                File.SetAttributes(Path.Combine(session, "LS", "System", "data.bin"), FileAttributes.ReadOnly);

                // No .als* file: refused.
                var noFile = Assert.ThrowsException<TiaMcpException>(() => MultiuserSessionFolder.Validate(session, 3));
                Assert.AreEqual(McpErrorCodes.UnsafeTarget, noFile.Code);

                File.WriteAllText(Path.Combine(session, "Pump_LS.als21"),
                    "<?xml version=\"1.0\" encoding=\"utf-8\"?><WorkspaceAddress id=\"3\" projectName=\"Pump\" serverUri=\"musrv:S1\" isExclusive=\"false\" />");

                // Another session id: refused.
                Assert.ThrowsException<TiaMcpException>(() => MultiuserSessionFolder.Validate(session, 4));
                MultiuserSessionFolder.Validate(session, 3);
                Assert.ThrowsException<TiaMcpException>(() => MultiuserSessionFolder.Validate(Path.GetPathRoot(root), 3));

                // A junction inside the session folder is removed without touching its target.
                var junction = Path.Combine(session, "LS", "Link");
                var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", "/c mklink /J \"" + junction + "\" \"" + outside + "\"")
                {
                    CreateNoWindow = true,
                    UseShellExecute = false
                });
                mklink.WaitForExit();

                var result = MultiuserSessionFolder.Delete(session);
                Assert.IsTrue(result.Deleted, result.Warning);
                Assert.IsNull(result.Warning);
                Assert.IsTrue(result.FreedBytes >= 1000);
                Assert.IsFalse(Directory.Exists(session));
                Assert.IsTrue(File.Exists(Path.Combine(outside, "keep.txt")));
                Assert.AreEqual(1, Directory.GetDirectories(root).Length, "no parked rest may stay");
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        }

        [TestMethod]
        public void SessionFolder_InUseIsKeptWithWarning()
        {
            var root = Path.Combine(Path.GetTempPath(), "TiaMcpXE-SessionFolder-" + Guid.NewGuid().ToString("N"));
            var session = Path.Combine(root, "Pump_LS");
            try
            {
                Directory.CreateDirectory(Path.Combine(session, "LS"));
                var file = Path.Combine(session, "LS", "open.bin");
                using (new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                {
                    var result = MultiuserSessionFolder.Delete(session);
                    Assert.IsFalse(result.Deleted);
                    StringAssert.Contains(result.Warning, session);
                    Assert.IsTrue(File.Exists(file), "nothing may be deleted when a file is in use");
                }
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        }

        [TestMethod]
        public void Registry_OffersEveryMultiuserFunctionWithTheRightClassification()
        {
            var tool = McpToolRegistry.Tools.Single(t => t.Name == "TiaMultiuser");
            var ops = tool.Operations.ToDictionary(o => o.Operation);
            foreach (var name in new[] { "serverList", "groupList", "projectList", "sessionList", "markingList", "lockState", "sessionState", "markState" })
            {
                Assert.IsTrue(ops[name].ReadOnly, name + " must be read-only");
            }

            foreach (var name in new[] { "serverDelete", "sessionDelete" })
            {
                Assert.IsTrue(ops[name].Destructive, name + " must be destructive");
            }

            foreach (var name in new[] { "serverCreate", "serverSet", "projectAdd", "sessionCreate", "sessionOpen", "serverProjectOpen", "mark", "unmark", "commit" })
            {
                Assert.IsFalse(ops[name].ReadOnly, name + " changes TIA or the server");
            }

            CollectionAssert.Contains(ops["commit"].Required, "comment");
            Assert.IsNotNull(McpServerInstructions.TryGetDocumentationMarkdown(McpServerInstructions.MultiuserResourceUri));
        }

        [TestMethod]
        public void Capabilities_MarkGroupsAndMarkingAsV20Features()
        {
            var groups = TiaVersionCapabilities.Features.Single(f => f.Id == "multiuserServerGroups");
            var marking = TiaVersionCapabilities.Features.Single(f => f.Id == "multiuserMarkObjects");
            Assert.AreEqual(20, groups.Since);
            Assert.AreEqual(20, marking.Since);
            CollectionAssert.Contains(TiaVersionCapabilities.ReferenceMissing(19).ToArray(), "multiuserMarkObjects");
            Assert.IsFalse(TiaVersionCapabilities.ReferenceMissing(20).Contains("multiuserServerGroups"));
        }

        [TestMethod]
        public void ServerDialogs_RecogniseCertificateAndLoginTitles()
        {
            Assert.IsTrue(MultiuserServerDialogs.IsServerDialogTitle("Confirm certificate"));
            Assert.IsTrue(MultiuserServerDialogs.IsServerDialogTitle("Zertifikat bestätigen"));
            Assert.IsTrue(MultiuserServerDialogs.IsServerDialogTitle("Log on to project server"));
            Assert.IsFalse(MultiuserServerDialogs.IsServerDialogTitle("Openness access (0033:000666)"));
            Assert.IsFalse(MultiuserServerDialogs.IsServerDialogTitle("Siemens"));
            Assert.IsFalse(MultiuserServerDialogs.IsServerDialogTitle(null));
            Assert.IsTrue(MultiuserServerDialogs.IsLicenseDialogTitle("Automation License Management - Safety Validation Assistant"));
            Assert.IsFalse(MultiuserServerDialogs.IsLicenseDialogTitle("Automation License Manager"));
            Assert.IsFalse(MultiuserServerDialogs.IsLicenseDialogTitle(null));
            var license = MultiuserServerDialogs.LicenseGuidance(1234, "Automation License Management - Safety Validation Assistant");
            StringAssert.Contains(license, "process 1234");
            Assert.IsTrue(MultiuserServerDialogs.Blocks(false, 1234, 1234));
            Assert.IsTrue(MultiuserServerDialogs.Blocks(false, 1234, null), "Target not known yet.");
            Assert.IsFalse(MultiuserServerDialogs.Blocks(false, 1234, 99), "A dialog of another TIA Portal does not block the call.");
            Assert.IsTrue(MultiuserServerDialogs.Blocks(true, 1234, 99), "Windows shows the certificate dialog in its own process.");
            Assert.AreEqual("license dialog", McpJsonRpcDispatcher.DialogName(license));
            Assert.IsTrue(MultiuserServerDialogs.IsWindowsSecurityTitle("Windows Security"));
            Assert.IsTrue(MultiuserServerDialogs.IsWindowsSecurityTitle("Windows-Sicherheit"));
            Assert.IsFalse(MultiuserServerDialogs.IsWindowsSecurityTitle("Settings"));
        }

        [TestMethod]
        public void SessionFile_ReadReturnsNullForMissingFolders()
        {
            Assert.IsNull(MultiuserSessionFile.Read(Path.Combine(Path.GetTempPath(), "TiaMcpXE-no-such-session-" + Guid.NewGuid().ToString("N"))));
        }
    }
}
