// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// TiaPlcOnline above the reader process, without a CPU: arguments, the confirmation of changing operations, the
    /// allowed target addresses, time limits and the mapping of connection errors. The reader is the built
    /// TiaMcpXE.OfflineReader.exe; the only connection goes to a closed port of this computer.
    /// </summary>
    [TestClass]
    public sealed class TiaPlcOnlineOperationsTests
    {
        private const string Local = "127.0.0.1";

        private OfflineReaderClient _reader;
        private TiaPlcOnlineOperations _operations;
        private FakeSink _sink;
        private string[] _allowedBefore;
        private string[] _allowedWriteBefore;

        [TestInitialize]
        public void SetUp()
        {
            _reader = new OfflineReaderClient(OfflineReaderProcessTests.ReaderExe());
            _operations = new TiaPlcOnlineOperations(_reader);
            _sink = new FakeSink();
            _allowedBefore = AllowedTargetAddresses.Allowed.ToArray();
            _allowedWriteBefore = AllowedTargetAddresses.AllowedWrite.ToArray();
            AllowedTargetAddresses.SetAllowed(new[] { Local }, new string[0]);
        }

        [TestCleanup]
        public void TearDown()
        {
            AllowedTargetAddresses.SetAllowed(_allowedBefore, _allowedWriteBefore);
            _reader.Dispose();
            OfflineReaderProcessTests.AssertNoReaderProcess("after the test");
        }

        [TestMethod]
        public async Task HostIsRequiredAndMustBeAnAddressOrName()
        {
            var missing = await Assert.ThrowsExceptionAsync<ArgumentException>(() => Run("plconline.status"));
            StringAssert.Contains(missing.Message, "args.host is required");
            var url = await Assert.ThrowsExceptionAsync<ArgumentException>(() => Run("plconline.status", ("host", "http://192.168.0.1/")));
            StringAssert.Contains(url.Message, "IP address or host name");
        }

        [TestMethod]
        public async Task AnAddressTheUserDidNotAllowIsRefusedBeforeAnyConnection()
        {
            AllowedTargetAddresses.SetAllowed(new string[0]);

            var ex = await Assert.ThrowsExceptionAsync<TiaMcpException>(() => Run("plconline.status", ("host", Local)));

            Assert.AreEqual(McpErrorCodes.PermissionDenied, ex.Code);
            StringAssert.Contains(ex.Message, "TiaPlcOnline(status) refused");
            StringAssert.Contains(ex.Hint, "tick Read");
        }

        [TestMethod]
        public async Task WritingAndStateChangesNeedTheWriteTickBeforeAnyConnection()
        {
            // SetUp allows Local for reading only.
            var write = await Assert.ThrowsExceptionAsync<TiaMcpException>(
                () => Run("plconline.write_values", ("host", Local), ("values", "{\"Motor_On\":\"TRUE\"}"), ("allowWrite", "true")));
            Assert.AreEqual(McpErrorCodes.PermissionDenied, write.Code);
            StringAssert.Contains(write.Message, "TiaPlcOnline(writeValues) refused");
            StringAssert.Contains(write.Message, "not allowed for write access");
            StringAssert.Contains(write.Hint, "tick Write");

            var state = await Assert.ThrowsExceptionAsync<TiaMcpException>(
                () => Run("plconline.set_operating_state", ("host", Local), ("state", "stop"), ("allowStateChange", "true")));
            Assert.AreEqual(McpErrorCodes.PermissionDenied, state.Code);
            StringAssert.Contains(state.Message, "not allowed for write access");
            AllowedTargetAddresses.DismissRequests();
        }

        [TestMethod]
        public async Task WritingAndStateChangesNeedTheirConfirmation()
        {
            var write = await Assert.ThrowsExceptionAsync<TiaMcpException>(
                () => Run("plconline.write_values", ("host", Local), ("values", "{\"Motor_On\":\"TRUE\"}")));
            Assert.AreEqual(McpErrorCodes.InvalidArgument, write.Code);
            StringAssert.Contains(write.Message, "allowWrite true");
            StringAssert.Contains(write.Message, "Nothing was written");

            var state = await Assert.ThrowsExceptionAsync<TiaMcpException>(
                () => Run("plconline.set_operating_state", ("host", Local), ("state", "stop"), ("allowStateChange", "yes")));
            Assert.AreEqual(McpErrorCodes.InvalidArgument, state.Code);
            StringAssert.Contains(state.Message, "allowStateChange true");
        }

        [TestMethod]
        public async Task RequiredArgumentsOfTheOperationsAreNamedWithWhatTheyTake()
        {
            var block = await Assert.ThrowsExceptionAsync<ArgumentException>(() => Run("plconline.block_source", ("host", Local)));
            StringAssert.Contains(block.Message, "args.block is required");
            StringAssert.Contains(block.Message, "FB12");
            var variables = await Assert.ThrowsExceptionAsync<ArgumentException>(() => Run("plconline.read_values", ("host", Local)));
            StringAssert.Contains(variables.Message, "args.variables is required");
            var values = await Assert.ThrowsExceptionAsync<ArgumentException>(() => Run("plconline.write_values", ("host", Local), ("allowWrite", "true")));
            StringAssert.Contains(values.Message, "args.values is required");
            var duration = await Assert.ThrowsExceptionAsync<ArgumentException>(
                () => Run("plconline.watch", ("host", Local), ("variables", "[\"%M0.0\"]"), ("durationSeconds", "301")));
            StringAssert.Contains(duration.Message, "args.durationSeconds must be an integer from 1 to 300");
            var unknown = await Assert.ThrowsExceptionAsync<TiaMcpException>(() => Run("plconline.nothing", ("host", Local)));
            Assert.AreEqual(McpErrorCodes.MethodNotFound, unknown.Code);
        }

        [TestMethod]
        public void TheTimeLimitCoversWhatTheCallAsksFor()
        {
            Assert.AreEqual(60, TiaPlcOnlineOperations.ReadTimeout(null, 60, 0, _sink).TotalSeconds);
            Assert.AreEqual(150, TiaPlcOnlineOperations.ReadTimeout(null, 60, 150, _sink).TotalSeconds, "a watch of 120 s needs more than the default");
            Assert.AreEqual(0, _sink.Notices.Count);
            Assert.AreEqual(150, TiaPlcOnlineOperations.ReadTimeout("20", 60, 150, _sink).TotalSeconds);
            StringAssert.Contains(_sink.Notices.Single(), "150 s was used");
            Assert.AreEqual(600, TiaPlcOnlineOperations.ReadTimeout(null, 60, 2500, _sink).TotalSeconds, "never above the maximum");
            Assert.ThrowsException<ArgumentException>(() => TiaPlcOnlineOperations.ReadTimeout("601", 60, 0, _sink));
        }

        [TestMethod]
        public async Task ACpuThatDoesNotAnswerIsAConnectionErrorWithAHint()
        {
            var port = FreePort();

            var ex = await Assert.ThrowsExceptionAsync<TiaMcpException>(
                () => Run("plconline.status", ("host", Local), ("port", port.ToString()), ("requestTimeoutSeconds", "3"), ("password", " secret ")));

            Assert.AreEqual(McpErrorCodes.PlcConnectionFailed, ex.Code);
            StringAssert.Contains(ex.Message, Local);
            StringAssert.Contains(ex.Hint, "TiaPlcOnline(status)");
            Assert.IsFalse(ex.Message.Contains("secret"), "the password is never part of a message");
            Assert.AreEqual(0, _reader.WarmProcessCount, "an online call never leaves a process");
        }

        [TestMethod]
        public async Task ReaderRefusesAnUnknownOnlineOperationAndAMissingConfirmationItself()
        {
            // The reader checks again on its own: a request that does not come from the bridge must not write either.
            var write = await ExpectToolErrorAsync(_reader.InvokeAsync(
                "online.writeValues",
                string.Empty,
                new Dictionary<string, string> { ["host"] = Local, ["values"] = "{\"a\":1}" },
                TimeSpan.FromSeconds(30),
                CancellationToken.None));
            Assert.AreEqual(McpErrorCodes.InvalidArgument, write.Code);
            StringAssert.Contains(write.Message, "allowWrite true");
            StringAssert.Contains(write.Hint, "TiaPlcOnline");

            var unknown = await ExpectToolErrorAsync(_reader.InvokeAsync(
                "online.format", string.Empty, new Dictionary<string, string> { ["host"] = Local }, TimeSpan.FromSeconds(30), CancellationToken.None));
            StringAssert.Contains(unknown.Message, "Unknown online operation");
            StringAssert.Contains(unknown.Message, "status");
        }

        [TestMethod]
        public async Task BlockFilesNeedsNoHostAndReadsAFolder()
        {
            var folder = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "BlockFileTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                AllowedTargetAddresses.SetAllowed(new string[0]);

                var result = await Run("plconline.block_files", ("folder", folder));

                Assert.IsFalse(result.ContainsKey("host"));
                var data = (Dictionary<string, object>)result["blockFiles"];
                Assert.AreEqual(0, ((JsonElement)data["count"]).GetInt32());
                StringAssert.Contains(((JsonElement)data["note"]).GetString(), "keepXml true");

                var missing = await Assert.ThrowsExceptionAsync<ArgumentException>(() => Run("plconline.block_files"));
                StringAssert.Contains(missing.Message, "args.folder is required");
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [TestMethod]
        public async Task BlockFilesMarksANetworkWithoutProgramAsEmpty()
        {
            var folder = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "BlockFileTests", Guid.NewGuid().ToString("N"));
            var block = Path.Combine(folder, "FC1");
            Directory.CreateDirectory(block);
            try
            {
                File.WriteAllText(Path.Combine(block, "2533_1_BodyDescription.xml"),
                    "<Network Lang=\"LAD_CLASSIC\" ProgrammingContext=\"Plain\" Mnemonic=\"International\" RefID=\"2\" NetPos=\"1\">"
                    + "<FlgNet><Parts><Part Gate=\"Contact\" UId=\"21\"/></Parts></FlgNet></Network>");
                File.WriteAllText(Path.Combine(block, "2533_2_BodyDescription.xml"),
                    "<Network Lang=\"LAD_CLASSIC\" ProgrammingContext=\"Plain\" Mnemonic=\"International\" RefID=\"3\" NetPos=\"2\"></Network>");

                foreach (var detail in new[] { "summary", "full" })
                {
                    var result = await Run("plconline.block_files", ("folder", folder), ("detail", detail));

                    var data = (Dictionary<string, object>)result["blockFiles"];
                    var networks = ((JsonElement)data["items"])[0].GetProperty("networks");
                    Assert.AreEqual(2, networks.GetArrayLength());
                    Assert.IsFalse(networks[0].TryGetProperty("empty", out _), detail);
                    Assert.IsTrue(networks[1].GetProperty("empty").GetBoolean(), detail);
                }
            }
            finally
            {
                Directory.Delete(folder, true);
            }
        }

        [DataTestMethod]
        [DataRow("Could not connect (192.168.0.1): Connection refused", "Check host and port")]
        [DataRow("Could not read the block: the CPU 192.168.0.1 did not answer in time.", "requestTimeoutSeconds")]
        [DataRow("Could not connect: the CPU 192.168.0.1 did not answer in time.", "No CPU answered")]
        [DataRow("The dictionary files were not found (folder \"dictionaries\" next to the application).", "install TiaMcpXE again")]
        [DataRow("Motor_On: PLC tag not found.", "TiaPlcOnline(tags)")]
        [DataRow("Data.Speed: the value \"abc\" cannot be written: bad format", "as in the block editors")]
        public void ConnectionHintsNameTheNextStep(string message, string expected)
        {
            StringAssert.Contains(OfflineReaderClient.PlcConnectionHint(message), expected);
        }

        [TestMethod]
        public void OnlineOperationsNeverUseAWarmProcess()
        {
            Assert.IsTrue(OfflineReaderClient.IsOnline("online.status"));
            Assert.IsFalse(OfflineReaderClient.IsOnline("structure"));
            Assert.IsFalse(OfflineReaderClient.IsOnline(null));
        }

        private static int FreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        private async Task<Dictionary<string, object>> Run(string method, params (string Key, string Value)[] arguments)
        {
            var source = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in arguments)
            {
                source[key] = value;
            }

            var result = await _operations.ExecuteAsync(method, new StringLookupArgs(source), _sink, CancellationToken.None);
            return (Dictionary<string, object>)result;
        }

        private static async Task<TiaMcpException> ExpectToolErrorAsync(Task task)
        {
            try
            {
                await task;
            }
            catch (TiaMcpException ex)
            {
                return ex;
            }

            Assert.Fail("The call should have failed.");
            return null;
        }

        private sealed class FakeSink : ITiaCallContextSink
        {
            public List<string> Notices { get; } = new List<string>();

            public void AddNotice(string notice) => Notices.Add(notice);

            public void RecordDefault(string key, string value)
            {
            }

            public void ReportProgress(int done, int total, string current)
            {
            }
        }
    }
}
