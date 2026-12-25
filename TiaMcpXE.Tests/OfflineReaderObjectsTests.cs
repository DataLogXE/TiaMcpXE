// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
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
    /// TiaProjectFile object kinds (kinds, list, get with faceplate), codeResolved of scripts and the warm reader
    /// processes that keep a project open between calls. The catalog runs on a small synthetic tree through the self test
    /// of the built reader, so no project file is needed.
    /// </summary>
    [TestClass]
    public sealed class OfflineReaderObjectsTests
    {
        private const string SelfTestVariable = "TIAMCPXE_OFFLINE_READER_SELFTEST";

        private const string Tree = @"{
  ""project"": {
    ""devices"": [
      {
        ""name"": ""Station_1"",
        ""plcs"": [ { ""name"": ""PLC_1"", ""blocks"": [ { ""name"": ""Main"", ""type"": ""OB"", ""networks"": [ { ""index"": 1 } ] } ], ""tagTables"": [], ""types"": [] } ],
        ""hmi"": [
          {
            ""name"": ""HMI_1"",
            ""screens"": [ { ""name"": ""Start"", ""items"": [] } ],
            ""tagTables"": [ { ""name"": ""Default"", ""tags"": [ { ""name"": ""Speed"", ""dataType"": ""Int"" } ] } ],
            ""discreteAlarms"": [ { ""name"": ""Alarm_1"", ""triggerTag"": ""DB_Alarms_word"", ""triggerBit"": 3, ""text"": { ""en-US"": ""Motor fault"" } } ]
          }
        ]
      }
    ],
    ""network"": { ""subnets"": [ { ""name"": ""PN/IE_1"" } ], ""portLinks"": [ [ ""A/Port_1"", ""B/Port_2"" ] ] }
  },
  ""library"": {
    ""libraries"": [
      {
        ""name"": ""Project library"",
        ""types"": [
          { ""name"": ""FP_Motor"", ""type"": ""FaceplateLibraryTypeData"", ""category"": ""user"", ""folderPath"": ""Drives"" },
          { ""name"": ""Logo"", ""type"": ""ImageLibraryTypeData"", ""category"": ""user"", ""folderPath"": """" }
        ]
      }
    ]
  },
  ""faceplates"": [
    {
      ""name"": ""FP_Motor"",
      ""folderPath"": ""Drives"",
      ""library"": ""Project library"",
      ""defaultVersion"": ""1.0.0"",
      ""latestVersion"": ""1.0.0"",
      ""instanceCount"": 1,
      ""versions"": [
        {
          ""version"": ""1.0.0"",
          ""state"": ""Committed"",
          ""isDefault"": true,
          ""scripts"": 5,
          ""scriptsListed"": 4,
          ""scriptsSkipped"": [ { ""name"": ""Script_9"", ""kind"": 2, ""reason"": ""no parent object"" } ],
          ""content"": {
            ""width"": 100,
            ""height"": 40,
            ""items"": [
              {
                ""name"": ""btnStart"",
                ""type"": ""HmiButton"",
                ""layerIndex"": 1,
                ""properties"": { ""Left"": 0, ""_TypeId"": 900 },
                ""parts"": { ""0x021c Font"": { ""_TypeId"": 20034 } },
                ""dynamizations"": [ { ""property"": ""Visible"", ""type"": ""Script"", ""code"": ""return Faceplate.Properties.Enabled;"" } ],
                ""events"": [ { ""name"": ""OnTapped"", ""language"": ""JavaScript"", ""code"": ""Tags(\""Start\"").Write(true);"", ""references"": { ""1"": ""Start"" } } ]
              }
            ],
            ""interface"": { ""present"": true, ""properties"": [ { ""name"": ""Enabled"", ""dataType"": ""Bool"" } ] },
            ""layers"": [ ""Ebene_0"", ""Ebene_1"", ""Ebene_2"", ""Buttons"" ],
            ""activeLayer"": ""Ebene_0"",
            ""events"": [ { ""name"": ""OnLoaded"", ""kind"": ""Faceplate.Event"", ""language"": ""JavaScript"", ""code"": ""Tags(\""Motor.speed\"").Write(0);"" } ],
            ""dynamizations"": [ { ""property"": ""#3502"", ""type"": ""Script"", ""code"": ""return 1;"", ""trigger"": { ""type"": ""Tags"", ""tags"": [ ""Motor.speed"" ] } } ],
            ""scriptModule"": {
              ""language"": ""JavaScript"",
              ""globalDefinitions"": {
                ""events"": ""// Insert definitions for events here\r\n"",
                ""dynamizations"": ""import * as #1:4Tools@GlobalAlias from \""123\""\r\nfunction Check(){ return #2:4Tools#3@GlobalReference.Limit; }""
              }
            }
          },
          ""instances"": []
        }
      ],
      ""instances"": [ { ""name"": ""Motor_1"", ""screen"": ""Start"", ""device"": ""HMI_1"", ""versionState"": { ""version"": ""1.0.0"", ""outdated"": false } } ]
    }
  ]
}";

        [TestCleanup]
        public void NoReaderAfter()
        {
            OfflineReaderProcessTests.AssertNoReaderProcess("after the test");
        }

        [TestMethod]
        public async Task CodeResolvedReplacesGlobalModulePlaceholdersAndControlCharacters()
        {
            var text = "import * as #565:4Lib@GlobalAlias from \"1846\"\r\n"
                + "x = #155:4Lib#163@GlobalReference.mainNav;\r\n"
                + "#142:4Lib#181@GlobalReference.#165:4b0c978be-08d5-4605-919c-030993b842b0#GetLayer#_ScriptModuleLibraryVersionFunctionResolver_(item);\r\n"
                + "s.\u000Etrim(); HMIRuntime.\u000FTrace(\"t\");";

            var data = await SelfTestAsync(("mode", "resolveScript"), ("text", text));

            Assert.AreEqual(
                "import * as Lib from \"Lib\"\r\nx = Lib.mainNav;\r\nLib.GetLayer(item);\r\ns.trim(); HMIRuntime.Trace(\"t\");",
                data.GetProperty("codeResolved").GetString());
        }

        [TestMethod]
        public async Task KindsCountTheObjectsOfTheTree()
        {
            var data = await ObjectsAsync("kinds");
            var counts = data.GetProperty("kinds").EnumerateArray().ToDictionary(k => k.GetProperty("objectKind").GetString(), k => k.GetProperty("count").GetInt32());

            Assert.AreEqual(1, counts["block"]);
            Assert.AreEqual(1, counts["hmiTag"]);
            Assert.AreEqual(1, counts["discreteAlarm"]);
            Assert.AreEqual(1, counts["faceplate"]);
            Assert.AreEqual(2, counts["libraryType"]);
            Assert.AreEqual(1, counts["portLink"]);
            Assert.AreEqual(1, counts["subnet"]);
        }

        /// <summary>The Openness calls the kinds name exist in the tool registry (the operations dialog shows them).</summary>
        [TestMethod]
        public async Task OpennessEquivalentsAreRealRegistryOperations()
        {
            var data = await ObjectsAsync("kinds");
            var wrong = new List<string>();
            foreach (var kind in data.GetProperty("kinds").EnumerateArray())
            {
                var openness = kind.GetProperty("openness").GetString();
                if (openness == "none")
                {
                    continue;
                }

                foreach (var call in openness.Split(new[] { "; " }, StringSplitOptions.None))
                {
                    var match = System.Text.RegularExpressions.Regex.Match(call, @"^(\w+)\((\w+)(?:, objectKind=(\w+))?\)$");
                    if (!match.Success)
                    {
                        wrong.Add(kind.GetProperty("objectKind").GetString() + ": '" + call + "' has not the form Tool(operation[, objectKind=kind])");
                        continue;
                    }

                    var arguments = new Dictionary<string, string> { [McpToolRegistry.OperationKey] = match.Groups[2].Value };
                    if (match.Groups[3].Success)
                    {
                        arguments[McpToolRegistry.ObjectKindKey] = match.Groups[3].Value;
                    }

                    if (!McpToolRegistry.TryResolveOperation(match.Groups[1].Value, arguments, out _, out _, out var error))
                    {
                        wrong.Add(kind.GetProperty("objectKind").GetString() + ": " + call + ": " + error);
                    }
                }
            }

            Assert.AreEqual(0, wrong.Count, string.Join(Environment.NewLine, wrong));
        }

        [TestMethod]
        public async Task ListGivesSummariesWithTypeKindAndFields()
        {
            var types = await ObjectsAsync("list", ("objectKind", "libraryType"), ("fields", "typeKind"));
            var kinds = types.GetProperty("items").EnumerateArray().ToDictionary(i => i.GetProperty("name").GetString(), i => i.GetProperty("typeKind").GetString());
            Assert.AreEqual("unifiedFaceplate", kinds["FP_Motor"]);
            Assert.AreEqual("graphic", kinds["Logo"]);

            var alarms = await ObjectsAsync("list", ("objectKind", "discreteAlarm"), ("device", "Station_1"));
            var alarm = alarms.GetProperty("items")[0];
            Assert.AreEqual("HMI_1", alarm.GetProperty("owner").GetString(), "a device name selects its HMI");
            Assert.AreEqual("DB_Alarms_word", alarm.GetProperty("triggerTag").GetString());
            Assert.AreEqual("Motor fault", alarm.GetProperty("text").GetProperty("en-US").GetString());
        }

        [TestMethod]
        public async Task ListPagesWithCursor()
        {
            var first = await ObjectsAsync("list", ("objectKind", "libraryType"), ("maxItems", "1"));
            Assert.AreEqual(2, first.GetProperty("count").GetInt32());
            Assert.AreEqual(1, first.GetProperty("returned").GetInt32());
            var cursor = first.GetProperty("nextCursor").GetString();

            var second = await ObjectsAsync("list", ("objectKind", "libraryType"), ("maxItems", "1"), ("cursor", cursor));
            Assert.AreEqual(1, second.GetProperty("returned").GetInt32());
            Assert.IsFalse(second.TryGetProperty("nextCursor", out _));
        }

        [TestMethod]
        public async Task GetFaceplateListsAllScriptsAndTellsWhatIsMissing()
        {
            var data = await ObjectsAsync("get", ("objectKind", "faceplate"), ("name", "FP_*"));
            var faceplate = data.GetProperty("items")[0];
            var version = faceplate.GetProperty("version");
            var scripts = version.GetProperty("scripts").EnumerateArray().ToList();

            Assert.AreEqual("1.0.0", version.GetProperty("version").GetString());
            CollectionAssert.AreEquivalent(
                new[] { "event OnTapped", "dynamization Visible", "event OnLoaded", "dynamization #3502", "globalDefinitions.dynamizations" },
                scripts.Select(s => s.GetProperty("trigger").GetString()).ToArray(),
                "item and faceplate events, dynamization scripts and non-empty global definitions; the empty template is left out");
            var global = scripts.Single(s => s.GetProperty("trigger").GetString() == "globalDefinitions.dynamizations");
            StringAssert.Contains(global.GetProperty("codeResolved").GetString(), "return Tools.Limit;");
            Assert.IsTrue(global.TryGetProperty("code", out _), "the raw text stays where it differs");
            var loaded = scripts.Single(s => s.GetProperty("trigger").GetString() == "event OnLoaded");
            Assert.AreEqual("faceplate", loaded.GetProperty("source").GetString());
            Assert.AreEqual("Tags(\"Motor.speed\").Write(0);", loaded.GetProperty("codeResolved").GetString());
            Assert.IsFalse(loaded.TryGetProperty("code", out _), "code only where it differs from codeResolved");
            var property = scripts.Single(s => s.GetProperty("trigger").GetString() == "dynamization #3502");
            Assert.AreEqual("Motor.speed", property.GetProperty("triggeredBy").GetProperty("tags")[0].GetString());
            Assert.IsTrue(scripts.All(s => s.TryGetProperty("codeResolved", out _)), "every script has codeResolved");

            var count = version.GetProperty("scriptCount");
            Assert.AreEqual(5, count.GetProperty("inFile").GetInt32());
            Assert.AreEqual(4, count.GetProperty("listed").GetInt32());
            Assert.AreEqual(1, count.GetProperty("skipped").GetInt32());
            Assert.AreEqual("no parent object", count.GetProperty("skippedScripts")[0].GetProperty("reason").GetString());
            Assert.AreEqual("Start", faceplate.GetProperty("instances").GetProperty("items")[0].GetProperty("screen").GetString());
        }

        [TestMethod]
        public async Task GetFaceplateLeavesOutInternalKeysAndUnusedLayers()
        {
            var data = await ObjectsAsync("get", ("objectKind", "faceplate"), ("name", "FP_Motor"));
            var version = data.GetProperty("items")[0].GetProperty("version");
            var item = version.GetProperty("items")[0];
            Assert.IsFalse(item.TryGetProperty("parts", out _), "parts only with includeKeys");
            Assert.IsFalse(item.GetProperty("properties").TryGetProperty("_TypeId", out _));
            var layers = version.GetProperty("layers").EnumerateArray().Select(l => l.GetProperty("name").GetString()).ToArray();
            CollectionAssert.AreEqual(new[] { "Ebene_1", "Buttons" }, layers, "the layer in use and the renamed one");
            Assert.AreEqual(4, version.GetProperty("layerCount").GetInt32());

            var keys = await ObjectsAsync("get", ("objectKind", "faceplate"), ("name", "FP_Motor"), ("includeKeys", "true"));
            var full = keys.GetProperty("items")[0].GetProperty("version");
            Assert.IsTrue(full.GetProperty("items")[0].TryGetProperty("parts", out _));
            Assert.AreEqual(4, full.GetProperty("layers").GetArrayLength());
        }

        [TestMethod]
        public async Task FieldsTakePathsDeeperNamesAndReportUnknownOnes()
        {
            var nested = await ObjectsAsync("get", ("objectKind", "faceplate"), ("name", "FP_Motor"), ("fields", "scripts"));
            var item = nested.GetProperty("items")[0];
            Assert.AreEqual(5, item.GetProperty("version").GetProperty("scripts").GetArrayLength(), "scripts is found under version");
            Assert.IsFalse(nested.TryGetProperty("unknownFields", out _));

            var path = await ObjectsAsync("get", ("objectKind", "faceplate"), ("name", "FP_Motor"), ("fields", "version.scriptCount,defaultVersion"));
            var projected = path.GetProperty("items")[0];
            Assert.AreEqual("1.0.0", projected.GetProperty("defaultVersion").GetString());
            Assert.AreEqual(5, projected.GetProperty("version").GetProperty("scriptCount").GetProperty("inFile").GetInt32());
            Assert.IsFalse(projected.GetProperty("version").TryGetProperty("scripts", out _));

            var unknown = await ObjectsAsync("get", ("objectKind", "faceplate"), ("name", "FP_Motor"), ("fields", "scripts,bogus"));
            Assert.AreEqual("bogus", unknown.GetProperty("unknownFields")[0].GetString());
            var valid = unknown.GetProperty("validFields").EnumerateArray().Select(v => v.GetString()).ToList();
            CollectionAssert.Contains(valid, "version");
            CollectionAssert.Contains(valid, "version.scripts");
        }

        [TestMethod]
        public async Task RenderWritesAnSvgFilePerObject()
        {
            var folder = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "RenderTests", Guid.NewGuid().ToString("N"));
            try
            {
                var data = await ObjectsAsync("render", ("objectKind", "faceplate"), ("name", "FP_Motor"), ("targetPath", folder), ("inline", "true"));
                var item = data.GetProperty("items")[0];
                var file = item.GetProperty("file").GetString();
                Assert.AreEqual(Path.Combine(folder, "FP_Motor.svg"), file);
                StringAssert.Contains(File.ReadAllText(file), "<svg");
                StringAssert.Contains(item.GetProperty("svg").GetString(), "<svg");
                Assert.AreEqual(100, item.GetProperty("width").GetInt32());

                var wrongKind = await ExpectToolErrorAsync(ObjectsAsync("render", ("objectKind", "block"), ("name", "Main"), ("targetPath", folder)));
                StringAssert.Contains(wrongKind.Message, "screen or faceplate");
            }
            finally
            {
                if (Directory.Exists(folder))
                {
                    Directory.Delete(folder, true);
                }
            }
        }

        [TestMethod]
        public async Task RenderReturnsTheItemTreeAndTellsWhenItReplacedAFile()
        {
            var folder = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "RenderTests", Guid.NewGuid().ToString("N"));
            try
            {
                var first = await ObjectsAsync("render", ("objectKind", "faceplate"), ("name", "FP_Motor"), ("targetPath", folder), ("elements", "true"));
                var item = first.GetProperty("items")[0];
                Assert.IsFalse(item.TryGetProperty("replacedFile", out _), "the folder was empty");
                Assert.IsFalse(item.TryGetProperty("svg", out _), "the SVG text only with inline");
                Assert.AreEqual(1, item.GetProperty("elementCount").GetInt32());
                var element = item.GetProperty("elements")[0];
                Assert.AreEqual("btnStart", element.GetProperty("name").GetString());
                Assert.AreEqual("HmiButton", element.GetProperty("type").GetString());
                Assert.AreEqual(0, element.GetProperty("left").GetDouble());
                Assert.IsFalse(element.TryGetProperty("properties", out _), "properties only with elementProperties");

                var second = await ObjectsAsync("render", ("objectKind", "faceplate"), ("name", "FP_Motor"), ("targetPath", folder), ("elements", "true"), ("elementProperties", "true"));
                var again = second.GetProperty("items")[0];
                Assert.IsTrue(again.GetProperty("replacedFile").GetBoolean(), "the file of the first call was replaced");
                Assert.IsTrue(again.GetProperty("elements")[0].TryGetProperty("properties", out _));
                Assert.AreEqual(1, Directory.GetFiles(folder).Length);
            }
            finally
            {
                if (Directory.Exists(folder))
                {
                    Directory.Delete(folder, true);
                }
            }
        }

        [TestMethod]
        public async Task RenderOfAVersionThatDoesNotExistSaysSoAndScreensAreDrawnToo()
        {
            var folder = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "RenderTests", Guid.NewGuid().ToString("N"));
            try
            {
                var missing = await ExpectToolErrorAsync(ObjectsAsync("render", ("objectKind", "faceplate"), ("name", "FP_Motor"), ("version", "9.9.9"), ("targetPath", folder)));
                StringAssert.Contains(missing.Message, "No image could be drawn");
                StringAssert.Contains(missing.Message, "9.9.9");

                var screen = await ObjectsAsync("render", ("objectKind", "screen"), ("name", "Start"), ("targetPath", folder));
                var file = screen.GetProperty("items")[0].GetProperty("file").GetString();
                Assert.AreEqual(Path.Combine(folder, "HMI_1_Start.svg"), file, "a screen file carries the HMI name");
                StringAssert.Contains(File.ReadAllText(file), "<svg");

                var noName = await ExpectToolErrorAsync(ObjectsAsync("render", ("objectKind", "screen"), ("targetPath", folder)));
                StringAssert.Contains(noName.Message, "name is required");
                var scale = await ExpectToolErrorAsync(ObjectsAsync("render", ("objectKind", "screen"), ("name", "Start"), ("scale", "20"), ("targetPath", folder)));
                StringAssert.Contains(scale.Message, "0.1 to 8");
            }
            finally
            {
                if (Directory.Exists(folder))
                {
                    Directory.Delete(folder, true);
                }
            }
        }

        [TestMethod]
        public async Task ListTakesFieldsAndReportsUnknownOnes()
        {
            var list = await ObjectsAsync("list", ("objectKind", "faceplate"), ("fields", "defaultVersion,bogus"));
            var item = list.GetProperty("items")[0];
            Assert.AreEqual("FP_Motor", item.GetProperty("name").GetString(), "name always stays");
            Assert.AreEqual("1.0.0", item.GetProperty("defaultVersion").GetString());
            Assert.IsFalse(item.TryGetProperty("folderPath", out _));
            Assert.AreEqual("bogus", list.GetProperty("unknownFields")[0].GetString());
            CollectionAssert.Contains(list.GetProperty("validFields").EnumerateArray().Select(v => v.GetString()).ToList(), "folderPath");
        }

        [TestMethod]
        public async Task OnlineArgumentsTakeListsReferencesAndNames()
        {
            var array = await SelfTestAsync(("mode", "onlineArguments"), ("variables", "[\"%M10.0\", \"Data.Axis[1,2].Position\"]"));
            Assert.AreEqual("Data.Axis[1,2].Position", array.GetProperty("variables")[1].GetString());
            var plain = await SelfTestAsync(("mode", "onlineArguments"), ("variables", "Motor_On, Data.Axis[1,2].Position; \"Data\".Speed"));
            CollectionAssert.AreEqual(
                new[] { "Motor_On", "Data.Axis[1,2].Position", "\"Data\".Speed" },
                plain.GetProperty("variables").EnumerateArray().Select(v => v.GetString()).ToArray(),
                "a comma inside the brackets of an array index does not split");

            var values = await SelfTestAsync(("mode", "onlineArguments"), ("values", "{\"Motor_On\":true,\"Data.Speed\":42,\"Data.Time\":\"T#2s\"}"));
            Assert.AreEqual("TRUE", values.GetProperty("values").GetProperty("Motor_On").GetString());
            Assert.AreEqual("42", values.GetProperty("values").GetProperty("Data.Speed").GetString());
            Assert.AreEqual("T#2s", values.GetProperty("values").GetProperty("Data.Time").GetString());
            var noObject = await ExpectToolErrorAsync(SelfTestAsync(("mode", "onlineArguments"), ("values", "Motor_On=1")));
            StringAssert.Contains(noObject.Message, "JSON object");
            var nested = await ExpectToolErrorAsync(SelfTestAsync(("mode", "onlineArguments"), ("values", "{\"Data\":{\"Speed\":1}}")));
            StringAssert.Contains(nested.Message, "elementary");

            var byReference = await SelfTestAsync(("mode", "onlineArguments"), ("block", "fb 12, DB5"));
            CollectionAssert.AreEqual(new[] { "FB12", "DB5" }, byReference.GetProperty("blocks").EnumerateArray().Select(v => v.GetString()).ToArray());
            var byName = await SelfTestAsync(("mode", "onlineArguments"), ("block", "[\"Motor*\", \"main\", \"Nope\"]"));
            CollectionAssert.AreEqual(new[] { "OB1", "FB12", "FB13" }, byName.GetProperty("blocks").EnumerateArray().Select(v => v.GetString()).ToArray());
            Assert.AreEqual("Nope", byName.GetProperty("missing")[0].GetString(), "a name without a block is reported, a wildcard is not");
            Assert.AreEqual(0, byName.GetProperty("similar").GetArrayLength(), "nothing is suggested for a name that resembles no block");

            var typo = await SelfTestAsync(("mode", "onlineArguments"), ("block", "Motro"));
            Assert.AreEqual("FB12", typo.GetProperty("similar")[0].GetString(), "a typing error suggests the closest block first");
            var part = await SelfTestAsync(("mode", "onlineArguments"), ("block", "Dat"));
            Assert.AreEqual("DB5", part.GetProperty("similar")[0].GetString());

            var padded = await SelfTestAsync(("mode", "onlineArguments"), ("text", "6ES7 155\u0001\u0000\u0000"));
            Assert.AreEqual("6ES7 155", padded.GetProperty("printable").GetString(), "control characters that pad a field are left out");
        }

        [TestMethod]
        public async Task SingleCharacterGetsQuotesOnlyForCharacterVariables()
        {
            async Task<string> Written(string text, string dataType) =>
                (await SelfTestAsync(("mode", "onlineArguments"), ("character", text), ("dataType", dataType))).GetProperty("character").GetString();

            Assert.AreEqual("'5'", await Written("5", "Char"), "5 is the character, not character code 5");
            Assert.AreEqual("'y'", await Written("y", "WChar"));
            Assert.AreEqual("5", await Written("5", "Int"));
            Assert.AreEqual("'y'", await Written("'y'", "Char"));
        }

        [TestMethod]
        public async Task DiagnosticsBufferIsNewestFirstAndNamesTheStopRequest()
        {
            async Task<int[]> Order(string seconds) =>
                (await SelfTestAsync(("mode", "onlineArguments"), ("seconds", seconds))).GetProperty("newestFirst").EnumerateArray().Select(v => v.GetInt32()).ToArray();

            CollectionAssert.AreEqual(new[] { 9, 7, 7, 2 }, await Order("2,7,7,9"), "the order of an S7-1200 is reversed");
            CollectionAssert.AreEqual(new[] { 9, 7, 2 }, await Order("9,7,2"), "the order of an S7-1500 stays");
            CollectionAssert.AreEqual(new[] { 3, 1, 9, 7, 2 }, await Order("3,1,9,7,2"), "a clock set back does not change the order");

            var stop = await SelfTestAsync(("mode", "onlineArguments"), ("stateChange", "CPU changes from RUN to STOP mode"));
            StringAssert.EndsWith(stop.GetProperty("stateChange").GetString(), "initiated request: STOP");
            var run = await SelfTestAsync(("mode", "onlineArguments"), ("stateChange", "CPU changes from STARTUP to RUN mode"));
            StringAssert.EndsWith(run.GetProperty("stateChange").GetString(), "WARM RESTART");
        }

        [TestMethod]
        public async Task NotFoundNamesTheKindThatHasTheName()
        {
            var ex = await ExpectToolErrorAsync(ObjectsAsync("get", ("objectKind", "screen"), ("name", "FP_Motor")));

            Assert.AreEqual(McpErrorCodes.NotFound, ex.Code);
            StringAssert.Contains(ex.Message, "faceplate 'FP_Motor'");
            StringAssert.Contains(ex.Message, "TiaProjectFile(get) with objectKind=faceplate and name=FP_Motor");
        }

        [TestMethod]
        public async Task WarmProcessServesSeveralCallsAndEndsWithTheClient()
        {
            var folder = Path.Combine(Path.GetTempPath(), "TiaMcpXE", "WarmPoolTests", Guid.NewGuid().ToString("N"), "Sample");
            Directory.CreateDirectory(Path.Combine(folder, "System"));
            File.WriteAllBytes(Path.Combine(folder, "Sample.ap21"), new byte[0]);
            File.WriteAllBytes(Path.Combine(folder, "System", "PEData.plf"), new byte[0]);
            try
            {
                using (var client = new OfflineReaderClient(OfflineReaderProcessTests.ReaderExe()))
                {
                    Assert.IsTrue(client.KeepProjectsOpen);
                    for (var i = 0; i < 3; i++)
                    {
                        // An empty PEData.plf is no project: each call fails in the reader, the process stays for the next one.
                        await ExpectToolErrorAsync(client.InvokeAsync("readState", folder, new Dictionary<string, string>(), TimeSpan.FromSeconds(30), CancellationToken.None));
                    }

                    Assert.AreEqual(1, client.WarmProcessCount, "one serve-mode process per project");
                    Assert.AreEqual(1, OfflineReaderProcessTests.RunningReaders().Count);
                }

                OfflineReaderProcessTests.AssertNoReaderProcess("after the client was disposed");
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(folder), true);
            }
        }

        /// <summary>
        /// On a real project (environment variable TIAMCPXE_TEST_PROJECT: folder, .apNN or archive with Unified faceplates):
        /// the second call on the unchanged project comes from the warm process in under a second.
        /// </summary>
        [TestMethod]
        public async Task SecondCallOnTheSameProjectIsCached()
        {
            var path = Environment.GetEnvironmentVariable("TIAMCPXE_TEST_PROJECT");
            if (string.IsNullOrWhiteSpace(path))
            {
                Assert.Inconclusive("Set TIAMCPXE_TEST_PROJECT to a project with faceplates to run this test.");
            }

            using (var client = new OfflineReaderClient(OfflineReaderProcessTests.ReaderExe()))
            {
                var list = await client.InvokeAsync("list", path, new Dictionary<string, string> { ["objectKind"] = "faceplate" }, TimeSpan.FromMinutes(5), CancellationToken.None);
                Assert.IsFalse(list.Cached);
                var name = list.Data.GetProperty("items")[0].GetProperty("name").GetString();

                var watch = System.Diagnostics.Stopwatch.StartNew();
                var get = await client.InvokeAsync("get", path, new Dictionary<string, string> { ["objectKind"] = "faceplate", ["name"] = name }, TimeSpan.FromMinutes(5), CancellationToken.None);
                watch.Stop();
                Console.WriteLine("first " + list.ElapsedMs + " ms, cached get " + watch.ElapsedMilliseconds + " ms, " + get.Data.GetRawText().Length + " chars");
                Assert.IsTrue(get.Cached);
                Assert.IsTrue(watch.ElapsedMilliseconds < 1000, "cached call took " + watch.ElapsedMilliseconds + " ms");
                Assert.IsTrue(get.Data.GetRawText().Length < 40000);
            }
        }

        private static Task<JsonElement> ObjectsAsync(string operation, params (string Key, string Value)[] arguments)
        {
            var all = new List<(string, string)> { ("mode", "objects"), ("objectOperation", operation), ("tree", Tree) };
            all.AddRange(arguments);
            return SelfTestAsync(all.ToArray());
        }

        private static async Task<JsonElement> SelfTestAsync(params (string Key, string Value)[] arguments)
        {
            using (var client = new OfflineReaderClient(OfflineReaderProcessTests.ReaderExe()))
            {
                client.Environment[SelfTestVariable] = "1";
                var map = arguments.ToDictionary(a => a.Key, a => a.Value);
                var response = await client.InvokeAsync("selfTest", null, map, TimeSpan.FromSeconds(30), CancellationToken.None);
                return response.Data;
            }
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

            Assert.Fail("The call did not fail.");
            return null;
        }
    }
}
