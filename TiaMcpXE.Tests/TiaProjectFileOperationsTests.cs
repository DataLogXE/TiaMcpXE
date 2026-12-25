// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// TiaProjectFile above the reader process: paths, saveFirst, unsavedChanges, notices and the mapping of the
    /// reader's errors. The TIA side is a fake host; the reader is the built TiaMcpXE.OfflineReader.exe.
    /// </summary>
    [TestClass]
    public sealed class TiaProjectFileOperationsTests
    {
        private string _folder;
        private TiaProjectFileOperations _operations;
        private FakeHost _host;
        private FakeSink _sink;

        [TestInitialize]
        public void SetUp()
        {
            // probe reads the file names only, so empty files are enough for the tests that need no project content.
            _folder = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "ProjectFileTests", Guid.NewGuid().ToString("N"), "Sample");
            Directory.CreateDirectory(_folder);
            File.WriteAllBytes(Path.Combine(_folder, "Sample.ap21"), new byte[0]);
            Directory.CreateDirectory(Path.Combine(_folder, "System"));
            File.WriteAllBytes(Path.Combine(_folder, "System", "PEData.plf"), new byte[0]);
            _operations = new TiaProjectFileOperations(new OfflineReaderClient(OfflineReaderProcessTests.ReaderExe()));
            _host = new FakeHost();
            _sink = new FakeSink();
        }

        [TestCleanup]
        public void TearDown()
        {
            _operations.Dispose();
            Directory.Delete(Path.GetDirectoryName(_folder), true);
            OfflineReaderProcessTests.AssertNoReaderProcess("after the test");
        }

        [TestMethod]
        public async Task MultiuserSession_FileAndFolderAreReadAsTheLocalSession()
        {
            // <session>\MU.als21 with the subfolders LS (local session) and SV (server project).
            var session = Path.Combine(Path.GetDirectoryName(_folder), "MU");
            foreach (var part in new[] { "LS", "SV" })
            {
                Directory.CreateDirectory(Path.Combine(session, part, "System"));
                File.WriteAllBytes(Path.Combine(session, part, "Pump.amc21"), new byte[0]);
                File.WriteAllBytes(Path.Combine(session, part, "System", "PEData.plf"), new byte[0]);
            }

            var sessionFile = Path.Combine(session, "MU.als21");
            File.WriteAllBytes(sessionFile, new byte[0]);
            var local = Path.Combine(session, "LS");

            foreach (var path in new[] { Path.Combine(local, "Pump.amc21"), local, sessionFile, session })
            {
                var result = await Run("projectfile.probe", ("path", path));
                Assert.AreEqual("V21", ((JsonElement)result["version"]).GetString(), path);
                Assert.AreEqual(local, TiaProjectFileOperations.ProjectDirectoryOf(path), path);
            }

            Assert.AreEqual(session, TiaProjectFileOperations.SessionFolderOf(local));
            Assert.IsNull(TiaProjectFileOperations.SessionFolderOf(_folder));
            Assert.AreEqual(_folder, TiaProjectFileOperations.ProjectDirectoryOf(Path.Combine(_folder, "Sample.ap21")));
        }

        [TestMethod]
        public async Task ProbeOfAFolderThatNoInstanceHasOpen()
        {
            var result = await Run("projectfile.probe", ("path", _folder));

            Assert.AreEqual(_folder, result["path"]);
            Assert.AreEqual("V21", ((JsonElement)result["version"]).GetString());
            Assert.IsNull(result["readState"], "probe loads nothing");
            Assert.AreEqual(false, result["unsavedChanges"]);
            Assert.IsNull(result["openInTia"]);
            Assert.IsFalse(result.ContainsKey("saved"));
            Assert.AreEqual(0, _sink.Notices.Count);
        }

        [TestMethod]
        public async Task ProbeOfAFileThatIsNoProjectSaysWhy()
        {
            var other = Path.Combine(_folder, "notes.txt");
            File.WriteAllText(other, "no project");

            var result = await Run("projectfile.probe", ("path", other));

            Assert.AreEqual(false, ((JsonElement)result["recognized"]).GetBoolean());
            var probe = (JsonElement)result["probe"];
            StringAssert.Contains(probe.GetProperty("reason").GetString(), "'.txt' is no TIA file type");
        }

        [TestMethod]
        public async Task CompareNeedsOtherPathAndSearchNeedsPattern()
        {
            var compare = await Assert.ThrowsExceptionAsync<ArgumentException>(() => Run("projectfile.compare", ("path", _folder)));
            StringAssert.Contains(compare.Message, "args.otherPath is required");
            var search = await Assert.ThrowsExceptionAsync<ArgumentException>(() => Run("projectfile.search", ("path", _folder)));
            StringAssert.Contains(search.Message, "args.pattern is required");
        }

        [TestMethod]
        public async Task CompareRefusesAnOtherPathThatDoesNotExist()
        {
            await Assert.ThrowsExceptionAsync<FileNotFoundException>(
                () => Run("projectfile.compare", ("path", _folder), ("otherPath", Path.Combine(_folder, "Nothing.zap21"))));
        }

        [TestMethod]
        public async Task PathComesFromTheBoundInstanceWhenLeftOut()
        {
            _host.BoundProjectPath = Path.Combine(_folder, "Sample.ap21");

            var result = await Run("projectfile.probe");

            Assert.AreEqual(_host.BoundProjectPath, result["path"]);
            Assert.AreEqual(_host.BoundProjectPath, _sink.Defaults["path"]);
            Assert.AreEqual(_folder, _host.AskedDirectory, "the .ap21 file stands for its folder");
        }

        [TestMethod]
        public async Task MissingPathWithoutBoundProjectIsRefused()
        {
            var ex = await Assert.ThrowsExceptionAsync<ArgumentException>(() => Run("projectfile.probe"));
            StringAssert.Contains(ex.Message, "args.path is required");
        }

        [TestMethod]
        public async Task PathThatDoesNotExistIsRefusedBeforeTheReaderStarts()
        {
            await Assert.ThrowsExceptionAsync<FileNotFoundException>(
                () => Run("projectfile.structure", ("path", Path.Combine(_folder, "Nothing.ap21"))));
            Assert.IsNull(_host.AskedDirectory);
        }

        [TestMethod]
        public async Task UnsavedChangesAreReportedAndNothingIsSavedWithoutSaveFirst()
        {
            _host.Open = new TiaProjectFileOpenState { ProcessId = 4711, Version = "V21", SessionAttached = true, UnsavedChanges = true };

            var result = await Run("projectfile.probe", ("path", _folder));

            Assert.AreEqual(true, result["unsavedChanges"]);
            Assert.AreEqual(0, _host.Saves);
            Assert.IsFalse(result.ContainsKey("saved"));
            Assert.AreEqual(1, _sink.Notices.Count);
            StringAssert.Contains(_sink.Notices[0], "saveFirst");
        }

        [TestMethod]
        public async Task SaveFirstSavesOnceWhenTheInstanceHasUnsavedChanges()
        {
            _host.Open = new TiaProjectFileOpenState { ProcessId = 4711, Version = "V21", SessionAttached = true, UnsavedChanges = true };

            var result = await Run("projectfile.probe", ("path", _folder), ("saveFirst", "true"));

            Assert.AreEqual(1, _host.Saves);
            Assert.AreEqual(true, result["saved"]);
            Assert.AreEqual(false, result["unsavedChanges"]);
            Assert.AreEqual(0, _sink.Notices.Count);
        }

        [TestMethod]
        public async Task SaveFirstDoesNotSaveAProjectWithoutChanges()
        {
            _host.Open = new TiaProjectFileOpenState { ProcessId = 4711, SessionAttached = true, UnsavedChanges = false };

            var result = await Run("projectfile.probe", ("path", _folder), ("saveFirst", "true"));

            Assert.AreEqual(0, _host.Saves);
            Assert.AreEqual(false, result["saved"]);
        }

        [TestMethod]
        public async Task SaveFirstWithoutSessionIsRefusedAndNothingIsRead()
        {
            _host.Open = new TiaProjectFileOpenState { ProcessId = 4711, SessionAttached = false, UnsavedChanges = null, Note = "no session" };

            var ex = await Assert.ThrowsExceptionAsync<TiaMcpException>(
                () => Run("projectfile.probe", ("path", _folder), ("saveFirst", "true")));

            Assert.AreEqual(McpErrorCodes.NotConnected, ex.Code);
            StringAssert.Contains(ex.Hint, "TiaInstance(attach)");
            Assert.AreEqual(0, _host.Saves);
        }

        [TestMethod]
        public async Task SaveFirstOnAProjectThatIsNotOpenOnlyAddsANotice()
        {
            var result = await Run("projectfile.probe", ("path", _folder), ("saveFirst", "true"));

            Assert.AreEqual(false, result["saved"]);
            Assert.AreEqual(1, _sink.Notices.Count);
            StringAssert.Contains(_sink.Notices[0], "saveFirst had no effect");
        }

        [TestMethod]
        public async Task UnknownStateOfAnOpenProjectIsNullWithANotice()
        {
            _host.Open = new TiaProjectFileOpenState { ProcessId = 4711, SessionAttached = false, UnsavedChanges = null, Note = "no session" };

            var result = await Run("projectfile.probe", ("path", _folder));

            Assert.IsNull(result["unsavedChanges"]);
            Assert.AreEqual(1, _sink.Notices.Count);
            StringAssert.Contains(_sink.Notices[0], "not known (no session)");
        }

        [TestMethod]
        public async Task TargetPathInsideTheProjectFolderIsRefused()
        {
            var ex = await Assert.ThrowsExceptionAsync<ArgumentException>(
                () => Run("projectfile.sources", ("path", _folder), ("targetPath", Path.Combine(_folder, "Export"))));
            StringAssert.Contains(ex.Message, "must not lie in the project folder");
            Assert.IsFalse(Directory.Exists(Path.Combine(_folder, "Export")));
        }

        [TestMethod]
        public async Task RenderTargetInsideTheProjectFolderIsRefusedAndRenderNeedsKindAndName()
        {
            var inside = await Assert.ThrowsExceptionAsync<ArgumentException>(
                () => Run("projectfile.render", ("path", _folder), ("objectKind", "screen"), ("name", "*"), ("targetPath", Path.Combine(_folder, "Images"))));
            StringAssert.Contains(inside.Message, "must not lie in the project folder");
            Assert.IsFalse(Directory.Exists(Path.Combine(_folder, "Images")));

            var noKind = await Assert.ThrowsExceptionAsync<ArgumentException>(() => Run("projectfile.render", ("path", _folder), ("name", "*")));
            StringAssert.Contains(noKind.Message, "args.objectKind is required");
            var noName = await Assert.ThrowsExceptionAsync<ArgumentException>(() => Run("projectfile.render", ("path", _folder), ("objectKind", "screen")));
            StringAssert.Contains(noName.Message, "args.name is required");
        }

        [TestMethod]
        public void DefaultFoldersOfRenderAndUploadLieUnderTheTempFolderAndDiffer()
        {
            var render = TiaPlcOnlineOperations.DefaultFolder("render");
            var upload = TiaPlcOnlineOperations.DefaultFolder("upload");

            StringAssert.StartsWith(render, Path.Combine(Path.GetTempPath(), "TiaMcpXE", "render"));
            StringAssert.StartsWith(upload, Path.Combine(Path.GetTempPath(), "TiaMcpXE", "upload"));
            Assert.IsFalse(Directory.Exists(render), "the folder is created by the reader, not by naming it");
        }

        [TestMethod]
        public async Task TimeoutOutsideItsRangeIsRefused()
        {
            await Assert.ThrowsExceptionAsync<ArgumentException>(() => Run("projectfile.probe", ("path", _folder), ("timeoutSeconds", "0")));
            await Assert.ThrowsExceptionAsync<ArgumentException>(() => Run("projectfile.probe", ("path", _folder), ("timeoutSeconds", "601")));
        }

        [TestMethod]
        public async Task FolderWithoutProjectDataIsReportedAsAToolError()
        {
            // The folder has the file names of a project but empty files: the reader refuses it, and its process ends.
            var ex = await Assert.ThrowsExceptionAsync<TiaMcpException>(() => Run("projectfile.structure", ("path", _folder)));
            Assert.IsFalse(string.IsNullOrEmpty(ex.Hint), "code " + ex.Code + ": " + ex.Message);
            Assert.AreNotEqual(McpErrorCodes.InternalError, ex.Code);
        }

        [TestMethod]
        public async Task FileThatIsNoTiaProjectIsReportedAsNotATiaProject()
        {
            var other = Path.Combine(_folder, "notes.txt");
            File.WriteAllText(other, "no project");

            var ex = await Assert.ThrowsExceptionAsync<TiaMcpException>(() => Run("projectfile.structure", ("path", other)));

            Assert.AreEqual(McpErrorCodes.NotATiaProject, ex.Code);
        }

        [DataTestMethod]
        [DataRow("PROJECT_LOCKED", McpErrorCodes.ProjectFileLocked)]
        [DataRow("CORRUPT_PROJECT", McpErrorCodes.ProjectFileCorrupt)]
        [DataRow("UNSUPPORTED_VERSION", McpErrorCodes.ProjectFileVersionUnsupported)]
        [DataRow("UNSUPPORTED_FORMAT", McpErrorCodes.ProjectFileVersionUnsupported)]
        [DataRow("NOT_A_TIA_PROJECT", McpErrorCodes.NotATiaProject)]
        [DataRow("TIME_LIMIT", McpErrorCodes.OfflineReaderTimeout)]
        [DataRow("OUT_OF_MEMORY", McpErrorCodes.OfflineReaderMemoryLimit)]
        [DataRow("INVALID_ARGUMENT", McpErrorCodes.InvalidArgument)]
        [DataRow("NOT_FOUND", McpErrorCodes.NotFound)]
        [DataRow("IO_ERROR", McpErrorCodes.OfflineReaderFailed)]
        [DataRow("INTERNAL", McpErrorCodes.OfflineReaderFailed)]
        [DataRow("PLC_CONNECTION", McpErrorCodes.PlcConnectionFailed)]
        [DataRow("PLC_ACCESS_DENIED", McpErrorCodes.PlcAccessDenied)]
        [DataRow("PLC_NOT_ALLOWED", McpErrorCodes.PlcOperationNotAllowed)]
        [DataRow("PLC_NOT_SUPPORTED", McpErrorCodes.PlcOperationNotAllowed)]
        [DataRow("PLC_REQUEST_TOO_LONG", McpErrorCodes.InvalidArgument)]
        [DataRow("NOT_A_STEP7_PROJECT", McpErrorCodes.NotAStep7Project)]
        public void ReaderErrorsMapToToolErrorsWithMessageAndHint(string readerCode, string expected)
        {
            using (var document = JsonDocument.Parse(
                "{\"code\":\"" + readerCode + "\",\"message\":\"The reader said so.\",\"exception\":\"X\",\"version\":\"V18\",\"supportedVersions\":[\"V19\",\"V20\",\"V21\"]}"))
            {
                var ex = OfflineReaderClient.ReaderError(document.RootElement, "structure", "60");

                Assert.AreEqual(expected, ex.Code);
                Assert.IsFalse(string.IsNullOrWhiteSpace(ex.Message));
                Assert.IsFalse(string.IsNullOrWhiteSpace(ex.Hint));
            }
        }

        private async Task<Dictionary<string, object>> Run(string method, params (string Key, string Value)[] arguments)
        {
            var source = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in arguments)
            {
                source[key] = value;
            }

            var result = await _operations.ExecuteAsync(method, new StringLookupArgs(source), _host, _sink, CancellationToken.None);
            return (Dictionary<string, object>)result;
        }

        private sealed class FakeHost : ITiaProjectFileHost
        {
            public TiaProjectFileOpenState Open { get; set; }

            public string BoundProjectPath { get; set; }

            public string AskedDirectory { get; private set; }

            public int Saves { get; private set; }

            public Task<TiaProjectFileOpenState> FindOpenProjectAsync(string projectDirectory, CancellationToken cancellationToken)
            {
                AskedDirectory = projectDirectory;
                return Task.FromResult(Open);
            }

            public Task SaveAsync(TiaProjectFileOpenState open, CancellationToken cancellationToken)
            {
                Saves++;
                return Task.CompletedTask;
            }

            public Task<string> TryGetBoundProjectPathAsync(CancellationToken cancellationToken)
            {
                return Task.FromResult(BoundProjectPath);
            }
        }

        private sealed class FakeSink : ITiaCallContextSink
        {
            public List<string> Notices { get; } = new List<string>();

            public Dictionary<string, string> Defaults { get; } = new Dictionary<string, string>();

            public void AddNotice(string notice) => Notices.Add(notice);

            public void RecordDefault(string key, string value) => Defaults[key] = value;

            public void ReportProgress(int done, int total, string current)
            {
            }
        }
    }
}
