// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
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
    /// S7-300/400 without a CPU and without STEP 7: TiaPlcOnline with protocol s7comm against <see cref="ReplayS7CommCpu"/>
    /// and TiaStep7Project against a small STEP 7 V5 project (Data\Step7Stl300.zip), both through the built reader.
    /// </summary>
    [TestClass]
    public sealed class Step7AndS7CommTests
    {
        private const string Local = "127.0.0.1";

        private static readonly string Project =
            Path.Combine(RepositorySource.RepositoryRoot, "TiaMcpXE.Tests", "Data", "Step7Stl300.zip");

        private OfflineReaderClient _reader;
        private ReplayS7CommCpu _cpu;
        private string[] _allowedBefore;
        private string[] _allowedWriteBefore;

        [TestInitialize]
        public void SetUp()
        {
            _reader = new OfflineReaderClient(OfflineReaderProcessTests.ReaderExe());
            _cpu = new ReplayS7CommCpu();
            _allowedBefore = AllowedTargetAddresses.Allowed.ToArray();
            _allowedWriteBefore = AllowedTargetAddresses.AllowedWrite.ToArray();
            AllowedTargetAddresses.SetAllowed(new[] { Local }, new[] { Local });
        }

        [TestCleanup]
        public void TearDown()
        {
            AllowedTargetAddresses.SetAllowed(_allowedBefore, _allowedWriteBefore);
            _cpu.Dispose();
            _reader.Dispose();
            OfflineReaderProcessTests.AssertNoReaderProcess("after the test");
        }

        [TestMethod]
        public async Task StatusTellsStateIdentificationAndConnection()
        {
            var result = await Cpu("status");

            var status = result.GetProperty("status");
            Assert.AreEqual("RUN", status.GetProperty("operatingState").GetString());
            Assert.IsTrue(status.GetProperty("isRunning").GetBoolean());
            Assert.AreEqual("V5.4.8", status.GetProperty("firmware").GetString());
            var connection = result.GetProperty("connection");
            Assert.AreEqual("s7comm", connection.GetProperty("protocol").GetString());
            Assert.AreEqual(2, connection.GetProperty("slot").GetInt32());
            Assert.IsFalse(connection.GetProperty("encrypted").GetBoolean());
        }

        [TestMethod]
        public async Task BlocksAreFilteredByTypeAndNumber()
        {
            var all = (await Cpu("blocks")).GetProperty("blocks");
            Assert.AreEqual(28, all.GetProperty("count").GetInt32());

            var some = (await Cpu("blocks", ("type", "FC"), ("name", "FC10*"))).GetProperty("blocks");
            CollectionAssert.AreEqual(
                new[] { "FC100", "FC101", "FC102", "FC103", "FC104", "FC105" },
                some.GetProperty("items").EnumerateArray().Select(b => b.GetProperty("block").GetString()).ToArray());
        }

        [TestMethod]
        public async Task BlockSourceIsAStatementListAndTheProjectAddsItsTexts()
        {
            var plain = (await Cpu("block_source", ("block", "FC100"))).GetProperty("blockSource").GetProperty("items")[0];
            StringAssert.Contains(plain.GetProperty("source").GetString(), "A     I 0.0");
            Assert.IsFalse(plain.TryGetProperty("inProject", out _));

            var named = (await Cpu("block_source", ("block", "FC100"), ("projectPath", Project), ("mnemonics", "german")))
                .GetProperty("blockSource").GetProperty("items")[0];
            Assert.IsTrue(named.GetProperty("inProject").GetBoolean());
            StringAssert.Contains(named.GetProperty("source").GetString(), "Network 1: A I 0.0");
            StringAssert.Contains(named.GetProperty("source").GetString(), "U     E 0.0");
        }

        [TestMethod]
        public async Task DataBlockIsBytesWithoutAndVariablesWithTheProject()
        {
            var bytes = (await Cpu("db_values", ("block", "DB1"))).GetProperty("dbValues");
            Assert.AreEqual(50, bytes.GetProperty("byteCount").GetInt32());
            Assert.AreEqual("DB1.DBB16", bytes.GetProperty("items")[1].GetProperty("address").GetString());
            StringAssert.Contains(bytes.GetProperty("note").GetString(), "projectPath");

            var named = (await Cpu("db_values", ("block", "DB1"), ("projectPath", Project), ("name", "Cycles"))).GetProperty("dbValues");
            var cycles = named.GetProperty("items").EnumerateArray().Single();
            Assert.AreEqual("INT", cycles.GetProperty("dataType").GetString());
            Assert.AreEqual("7188", cycles.GetProperty("value").GetString(), "the value of the CPU, not the one of the project (0)");

            var noNames = await Fails(Cpu("db_values", ("block", "DB1"), ("name", "Cycles")));
            StringAssert.Contains(noNames.Message, "name needs projectPath");
        }

        [TestMethod]
        public async Task ValuesAreReadByAddressAndAWrongOneIsMarked()
        {
            var values = (await Cpu("read_values", ("variables", "[\"MW10\",\"%MW10:INT\",\"M1.0\",\"DB99.DBW0\"]"))).GetProperty("readValues");

            Assert.AreEqual(4, values.GetProperty("count").GetInt32());
            Assert.AreEqual(1, values.GetProperty("failed").GetInt32());
            var items = values.GetProperty("items");
            Assert.AreEqual("16#0A0B", items[0].GetProperty("value").GetString());
            Assert.AreEqual("2571", items[1].GetProperty("value").GetString());
            Assert.AreEqual("INT", items[1].GetProperty("dataType").GetString());
            Assert.AreEqual("TRUE", items[2].GetProperty("value").GetString());
            Assert.AreEqual(JsonValueKind.Null, items[3].GetProperty("value").ValueKind);
            Assert.IsFalse(string.IsNullOrEmpty(items[3].GetProperty("error").GetString()));

            var name = await Fails(Cpu("read_values", ("variables", "[\"Motor_On\"]")));
            Assert.AreEqual(McpErrorCodes.NotFound, name.Code);
            StringAssert.Contains(name.Message, "absolute addresses");
        }

        [TestMethod]
        public async Task WatchReturnsChangesOrEveryReading()
        {
            var changes = (await Cpu("watch", ("variables", "MW10,MW12"), ("durationSeconds", "1"), ("cycleMs", "200"))).GetProperty("watch");
            Assert.AreEqual(2, changes.GetProperty("changeCount").GetInt32(), "the values once, nothing changes");
            Assert.AreEqual(2, changes.GetProperty("latest").GetArrayLength());

            var samples = (await Cpu("watch", ("variables", "MW10,MW12"), ("durationSeconds", "1"), ("cycleMs", "200"), ("mode", "samples"))).GetProperty("watch");
            Assert.AreEqual(2, samples.GetProperty("variables").GetArrayLength());
            var count = samples.GetProperty("sampleCount").GetInt32();
            Assert.IsTrue(count >= 2 && count <= 6, "one reading at the start, then every 200 ms: " + count);
            Assert.AreEqual("16#0C0D", samples.GetProperty("samples")[count - 1].GetProperty("values")[1].GetString());

            var limited = (await Cpu("watch", ("variables", "MW10"), ("durationSeconds", "5"), ("cycleMs", "100"), ("mode", "samples"), ("maxChanges", "2"))).GetProperty("watch");
            Assert.AreEqual(2, limited.GetProperty("sampleCount").GetInt32());
            Assert.IsTrue(limited.GetProperty("truncated").GetBoolean());

            var wrong = await Fails(Cpu("watch", ("variables", "MW10"), ("mode", "poll")));
            StringAssert.Contains(wrong.Message, "changes or samples");
        }

        [TestMethod]
        public async Task DiagnosticsAlarmsUploadAndMonitorWork()
        {
            var diagnostics = (await Cpu("diagnostics", ("maxItems", "2"))).GetProperty("diagnostics");
            Assert.AreEqual("Mode change STARTUP to RUN", diagnostics.GetProperty("items")[0].GetProperty("text").GetString());

            var alarms = (await Cpu("alarms")).GetProperty("alarms");
            Assert.AreEqual("16#60000001", alarms.GetProperty("items")[0].GetProperty("alarmId").GetString());

            var folder = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "S7CommTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var upload = (await Cpu("upload", ("targetPath", folder))).GetProperty("upload");
                Assert.IsTrue(File.Exists(Path.Combine(folder, "FC100.awl")));
                Assert.IsTrue(File.Exists(upload.GetProperty("index").GetString()));
            }
            finally
            {
                Directory.Delete(folder, true);
            }

            var check = (await Cpu("monitor_check", ("block", "FC1"))).GetProperty("monitorCheck").GetProperty("items")[0];
            Assert.IsTrue(check.GetProperty("canMonitor").GetBoolean());
            var monitor = (await Cpu("monitor", ("block", "FC1"), ("detail", "structured"))).GetProperty("monitor");
            Assert.AreEqual(14, monitor.GetProperty("samples")[0].GetProperty("lines").GetArrayLength());
            StringAssert.Contains(monitor.GetProperty("samples")[0].GetProperty("text").GetString(), "L #PAR1");
        }

        [TestMethod]
        public async Task WhatS7CommDoesNotOfferIsRefusedAndWritesNothing()
        {
            var write = await Fails(Cpu("write_values", ("values", "{\"MW10\":\"1\"}"), ("allowWrite", "true")));
            Assert.AreEqual(McpErrorCodes.InvalidArgument, write.Code);
            StringAssert.Contains(write.Message, "only reads");
            var tags = await Fails(Cpu("tags"));
            StringAssert.Contains(tags.Message, "not available with protocol s7comm");
            var user = await Fails(Cpu("status", ("userName", "operator")));
            StringAssert.Contains(user.Message, "no users");
            var name = await Fails(Cpu("block_source", ("block", "Scale")));
            StringAssert.Contains(name.Message, "holds no block names");
        }

        [TestMethod]
        public async Task WithoutProtocolTheErrorNamesTheArgument()
        {
            var ex = await Fails(Online("status"));
            Assert.AreEqual(McpErrorCodes.InvalidArgument, ex.Code);
            StringAssert.Contains(ex.Message, "pass protocol s7comm");

            var slot = await Fails(Online("status", ("slot", "2")));
            StringAssert.Contains(slot.Message, "belong to protocol s7comm");
        }

        [TestMethod]
        public async Task ProjectOverviewBlocksAndSymbols()
        {
            var overview = await Step7("overview");
            Assert.AreEqual("project", overview.GetProperty("kind").GetString());
            Assert.AreEqual(30, overview.GetProperty("overview").GetProperty("programs")[0].GetProperty("blockCount").GetInt32());

            var blocks = (await Step7("blocks", ("name", "Scale"))).GetProperty("blocks").GetProperty("items");
            Assert.AreEqual("FC1", blocks.EnumerateArray().Single().GetProperty("block").GetString());

            var symbols = (await Step7("symbols", ("name", "C1"))).GetProperty("symbols").GetProperty("items");
            Assert.AreEqual("Part_Counter", symbols.EnumerateArray().Single().GetProperty("name").GetString());
        }

        [TestMethod]
        public async Task ProjectSourcesAndValues()
        {
            var scl = (await Step7("block_source", ("block", "FC20"))).GetProperty("blockSource").GetProperty("items")[0];
            StringAssert.Contains(scl.GetProperty("sclSource").GetString(), "IF Value < Low THEN");
            StringAssert.Contains(scl.GetProperty("source").GetString(), "L     #Value");

            var values = (await Step7("db_values", ("block", "DB1"), ("name", "Motor.Speed"))).GetProperty("dbValues");
            Assert.AreEqual("100", values.GetProperty("items").EnumerateArray().Single().GetProperty("value").GetString());

            var text = (await Step7("sources", ("name", "SCL*"))).GetProperty("sources").GetProperty("items")[0];
            StringAssert.Contains(text.GetProperty("text").GetString(), "FUNCTION FC20");

            var folder = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "Step7Tests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
            try
            {
                var export = (await Step7("sources", ("targetPath", folder))).GetProperty("sources");
                Assert.AreEqual(5, export.GetProperty("count").GetInt32());
                Assert.AreEqual(5, Directory.GetFiles(folder, "*", SearchOption.AllDirectories).Length);
            }
            finally
            {
                Directory.Delete(folder, true);
            }

            Assert.AreEqual(0, (await Step7("hardware")).GetProperty("hardware").GetProperty("count").GetInt32());
            Assert.AreEqual(0, (await Step7("networks")).GetProperty("networks").GetProperty("connections").GetArrayLength());
        }

        [TestMethod]
        public async Task ProjectErrorsNameTheNextStep()
        {
            var block = await Fails(Step7("block_source", ("block", "FC999")));
            Assert.AreEqual(McpErrorCodes.NotFound, block.Code);
            StringAssert.Contains(block.Hint, "TiaStep7Project(blocks)");
            var type = await Fails(Step7("db_values", ("block", "FC2")));
            StringAssert.Contains(type.Hint, "TiaStep7Project with operation help and topic=dbValues");

            var operations = new TiaStep7ProjectOperations(_reader);
            var other = await Fails(operations.ExecuteAsync(
                "step7project.overview", Arguments(("path", RepositorySource.PlcOnlineOperationsPath)), CancellationToken.None));
            Assert.AreEqual(McpErrorCodes.NotAStep7Project, other.Code);
            StringAssert.Contains(other.Hint, "TiaProjectFile");
            await Assert.ThrowsExceptionAsync<ArgumentException>(
                () => operations.ExecuteAsync("step7project.overview", Arguments(), CancellationToken.None));
            Assert.AreEqual(0, _reader.WarmProcessCount);
        }

        /// <summary>tools/call as a client sends it (typed JSON arguments), through dispatcher, router and reader, alone and in a TiaBatch.</summary>
        [TestMethod]
        public async Task ToolCallsAndABatchReachTheCpu()
        {
            var before = Environment.GetEnvironmentVariable(OfflineReaderClient.ExecutablePathVariable);
            Environment.SetEnvironmentVariable(OfflineReaderClient.ExecutablePathVariable, OfflineReaderProcessTests.ReaderExe());
            var state = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "S7CommTests", Guid.NewGuid().ToString("N") + ".json");
            try
            {
                using (var router = new TiaSessionRouter(state))
                {
                    var dispatcher = new McpJsonRpcDispatcher(
                        (call, ct) => router.ExecuteMcpInstanceMethodAsync(call.BridgeMethod, call.Arguments, ct, call), "TiaMcpXE-Test", new McpDispatcherOptions());

                    var values = await Call(dispatcher, "TiaPlcOnline", new
                    {
                        operation = "readValues", host = Local, port = _cpu.Port, protocol = "s7comm", rack = 0, slot = 2, variables = new[] { "MW10:INT", "M1.0" }
                    });
                    Assert.AreEqual("2571", values.GetProperty("readValues").GetProperty("items")[0].GetProperty("value").GetString());

                    var samples = await Call(dispatcher, "TiaPlcOnline", new
                    {
                        operation = "watch", host = Local, port = _cpu.Port, protocol = "s7comm", variables = "MW10", durationSeconds = 1, cycleMs = 250, mode = "samples"
                    });
                    Assert.IsTrue(samples.GetProperty("watch").GetProperty("sampleCount").GetInt32() >= 2);

                    var batch = await Call(dispatcher, "TiaBatch", new
                    {
                        operation = "run",
                        calls = new object[]
                        {
                            new { id = "status", tool = "TiaPlcOnline", operation = "status", host = Local, port = _cpu.Port, protocol = "s7comm" },
                            new { id = "values", tool = "TiaPlcOnline", operation = "dbValues", host = Local, port = _cpu.Port, protocol = "s7comm", block = "DB1", projectPath = Project },
                            new { id = "project", tool = "TiaStep7Project", operation = "dbValues", path = Project, block = "DB1" }
                        }
                    });
                    Assert.AreEqual(3, batch.GetProperty("succeeded").GetInt32(), batch.GetRawText());
                }
            }
            finally
            {
                Environment.SetEnvironmentVariable(OfflineReaderClient.ExecutablePathVariable, before);
                File.Delete(state);
            }
        }

        private static async Task<JsonElement> Call(McpJsonRpcDispatcher dispatcher, string tool, object arguments)
        {
            var request = JsonSerializer.SerializeToElement(new { jsonrpc = "2.0", id = 1, method = "tools/call", @params = new { name = tool, arguments } });
            var result = Json(await dispatcher.HandleAsync(request, CancellationToken.None)).GetProperty("result");
            var text = result.GetProperty("content")[0].GetProperty("text").GetString();
            Assert.IsFalse(result.GetProperty("isError").GetBoolean(), text);
            return JsonDocument.Parse(text).RootElement;
        }

        [TestMethod]
        public void TheProjectFolderOfAPathIsProtectedFromExports()
        {
            Assert.IsNull(TiaStep7ProjectOperations.ProjectDirectoryOf(Project), "an archive has no folder to protect");
            Assert.AreEqual(@"C:\S7Proj\Plant", TiaStep7ProjectOperations.ProjectDirectoryOf(@"C:\S7Proj\Plant\Plant.s7p"));
        }

        private Task<JsonElement> Cpu(string method, params (string Key, string Value)[] arguments)
        {
            return Online(method, arguments.Concat(new[] { ("protocol", "s7comm") }).ToArray());
        }

        private async Task<JsonElement> Online(string method, params (string Key, string Value)[] arguments)
        {
            var all = arguments.Concat(new[] { ("host", Local), ("port", _cpu.Port.ToString()) }).ToArray();
            return Json(await new TiaPlcOnlineOperations(_reader)
                .ExecuteAsync(TiaPlcOnlineOperations.MethodPrefix + method, Arguments(all), null, CancellationToken.None));
        }

        private async Task<JsonElement> Step7(string method, params (string Key, string Value)[] arguments)
        {
            return Json(await new TiaStep7ProjectOperations(_reader).ExecuteAsync(
                TiaStep7ProjectOperations.MethodPrefix + method, Arguments(arguments.Concat(new[] { ("path", Project) }).ToArray()), CancellationToken.None));
        }

        private static JsonElement Json(object result)
        {
            return JsonDocument.Parse(JsonSerializer.Serialize(result)).RootElement;
        }

        private static StringLookupArgs Arguments(params (string Key, string Value)[] arguments)
        {
            return new StringLookupArgs(arguments.ToDictionary(a => a.Key, a => a.Value, StringComparer.OrdinalIgnoreCase));
        }

        private static async Task<TiaMcpException> Fails(Task task)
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
    }
}
