// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Text;
using System.Text.Json.Nodes;

namespace TiaMcpXE.OfflineReader;

/// <summary>
/// Faults on request, for the process life tests of the bridge (timeout, crash, full pipes, memory limit). Only
/// active when the environment variable <see cref="EnableVariable"/> is 1; the MCP tool does not offer it.
/// </summary>
internal static class SelfTest
{
    public const string Operation = "selfTest";

    public const string EnableVariable = "TIAMCPXE_OFFLINE_READER_SELFTEST";

    public static JsonNode Run(ReaderRequest request, CancellationToken cancellationToken)
    {
        if (Environment.GetEnvironmentVariable(EnableVariable) != "1")
        {
            throw new ReaderArgumentException("Unknown operation '" + Operation + "'.");
        }

        var mode = request.Text("mode") ?? "echo";
        switch (mode)
        {
            case "echo":
                // A result of the requested size: more than a pipe buffer holds, so the parent must read while this writes.
                return new JsonObject
                {
                    ["echo"] = request.Text("text"),
                    ["processId"] = Environment.ProcessId,
                    ["processStarted"] = System.Diagnostics.Process.GetCurrentProcess().StartTime.Ticks,
                    ["payload"] = new string('x', (int)(request.Number("size") ?? 0))
                };
            case "sleep":
                // Does not look at the time limit: a reader that hangs.
                Thread.Sleep(TimeSpan.FromMilliseconds(request.Number("ms") ?? 600000));
                return new JsonObject { ["slept"] = true };
            case "cooperativeSleep":
                cancellationToken.WaitHandle.WaitOne(TimeSpan.FromMilliseconds(request.Number("ms") ?? 600000));
                cancellationToken.ThrowIfCancellationRequested();
                return new JsonObject { ["slept"] = true };
            case "crash":
                throw new SelfTestCrashException();
            case "exit":
                Environment.Exit((int)(request.Number("code") ?? 7));
                return new JsonObject();
            case "garbage":
                using (var stdout = Console.OpenStandardOutput())
                {
                    var bytes = Encoding.UTF8.GetBytes("this is no JSON {");
                    stdout.Write(bytes, 0, bytes.Length);
                }

                Environment.Exit(0);
                return new JsonObject();
            case "flood":
                // Fills stderr first, then stdout: a parent that reads only one pipe would block this process.
                var line = new string('e', 1023);
                var lines = (request.Number("size") ?? (1 << 20)) / 1024;
                for (var i = 0; i < lines; i++)
                {
                    Console.Error.WriteLine(line);
                }

                return new JsonObject { ["payload"] = new string('x', (int)(request.Number("size") ?? (1 << 20))) };
            case "allocate":
                // Touches every page, so the memory limit of the Job Object applies.
                var blocks = new List<byte[]>();
                var megabytes = request.Number("megabytes") ?? 64;
                for (var i = 0; i < megabytes; i++)
                {
                    var block = new byte[1 << 20];
                    Array.Fill(block, (byte)1);
                    blocks.Add(block);
                }

                return new JsonObject { ["allocatedMegabytes"] = blocks.Count };
            case "resolveScript":
                // codeResolved of one script text.
                return new JsonObject { ["codeResolved"] = ScriptText.Resolve(request.Text("text")) };
            case "onlineArguments":
                // How TiaPlcOnline reads its list arguments: variables, values and block, without a CPU.
                var parsed = new JsonObject();
                if (request.Text("variables") != null)
                {
                    parsed["variables"] = new JsonArray(ReaderOnline.Variables(request.Text("variables")).Select(v => (JsonNode)v).ToArray());
                }

                if (request.Text("values") != null)
                {
                    parsed["values"] = new JsonObject(ReaderOnline.Values(request.Text("values")).Select(v => new KeyValuePair<string, JsonNode?>(v.Key, v.Value)));
                }

                if (request.Text("block") != null)
                {
                    var selector = ReaderOnline.BlockSelector.Parse(request.Text("block")!);
                    var sampleBlocks = new[]
                    {
                        new OpenPEData.Online.S7CommPlus.OnlineBlock("OB", 1, "Main", null),
                        new OpenPEData.Online.S7CommPlus.OnlineBlock("FB", 12, "Motor", null),
                        new OpenPEData.Online.S7CommPlus.OnlineBlock("FB", 13, "MotorGroup", null),
                        new OpenPEData.Online.S7CommPlus.OnlineBlock("DB", 5, "Data", null)
                    };
                    parsed["blocks"] = new JsonArray(sampleBlocks.Where(selector.Matches).Select(b => (JsonNode)(b.Type + b.Number)).ToArray());
                    var missing = selector.Missing(sampleBlocks).ToList();
                    parsed["missing"] = new JsonArray(missing.Select(m => (JsonNode)m).ToArray());
                    parsed["similar"] = new JsonArray(ReaderOnline.SimilarBlocks(sampleBlocks, missing, new[] { "OB", "FB", "FC" })
                        .Select(b => (JsonNode)(b.Type + b.Number)).ToArray());
                }

                if (request.Text("text") != null)
                {
                    parsed["printable"] = ReaderOnline.Printable(request.Text("text"));
                }

                if (request.Text("character") != null)
                {
                    parsed["character"] = ReaderOnline.CharacterForWriting(request.Text("character")!, request.Text("dataType"));
                }

                if (request.Text("stateChange") != null)
                {
                    parsed["stateChange"] = ReaderOnline.StateChangeText(
                        "CPU info: Communication initiated request: WARM RESTART", new[] { request.Text("stateChange")! });
                }

                if (request.Text("seconds") != null)
                {
                    parsed["newestFirst"] = new JsonArray(ReaderOnline.NewestFirst(
                        request.Text("seconds")!.Split(',').Select(int.Parse), s => new DateTime(2020, 1, 1).AddSeconds(s)).Select(s => (JsonNode)s).ToArray());
                }

                return parsed;
            case "objects":
                // list, get, kinds or search-free catalog checks on a given tree instead of a project.
                var tree = JsonNode.Parse(request.Text("tree") ?? "{}") as JsonObject
                    ?? throw new ReaderArgumentException("tree must be a JSON object.");
                return (request.Text("objectOperation") ?? "list") switch
                {
                    "kinds" => ReaderObjects.Kinds(tree, request),
                    "get" => ReaderObjects.Get(tree, request),
                    "render" => ReaderRender.Run(tree, request),
                    _ => ReaderObjects.List(tree, request)
                };
            default:
                throw new ReaderArgumentException("Unknown self test mode '" + mode + "'.");
        }
    }
}

/// <summary>Not caught by the operation runner: ends the process like an unexpected fault in the reader.</summary>
internal sealed class SelfTestCrashException : Exception
{
    public SelfTestCrashException()
        : base("Self test crash.")
    {
    }
}
