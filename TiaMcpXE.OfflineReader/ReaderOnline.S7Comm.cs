// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Diagnostics;
using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using OpenPEData.Blocks.Mc7;
using OpenPEData.Online;
using OpenPEData.Online.S7Comm;
using OpenPEData.Online.S7CommPlus;
using OpenPEData.Projects.Step7;

namespace TiaMcpXE.OfflineReader;

/// <summary>
/// TiaPlcOnline with protocol s7comm: S7-300, S7-400 and other CPUs with the classic S7 protocol (ET 200 CPU, WinAC).
/// These CPUs hold no names: blocks are type and number, values absolute addresses. A STEP 7 V5 project (projectPath)
/// adds names, comments and the declaration of a data block. The connection only reads.
/// </summary>
internal static partial class ReaderOnline
{
    internal const string ProtocolS7CommPlus = "s7commplus";
    internal const string ProtocolS7Comm = "s7comm";

    private const int HexRowBytes = 16;

    private const string AddressAdvice = " Pass absolute addresses such as MW10, M1.0, IW2:INT, DB1.DBX0.1, DB1.DBD4:REAL, T5 or C3: "
        + "an S7-300/400 holds no names; TiaStep7Project(symbols) shows the address of a symbol.";

    /// <summary>The operations that protocol s7comm offers.</summary>
    internal static readonly string[] S7CommOperations =
    {
        "status", "blocks", "blockSource", "dbValues", "readValues", "watch", "diagnostics", "alarms", "hardware", "upload",
        "monitorCheck", "monitor"
    };

    private static readonly string[] SystemBlockTypes = { "SFC", "SFB", "SDB" };

    private static readonly Regex ClassicBlockReference =
        new Regex(@"^\s*(OB|FB|FC|DB|SDB|SFC|SFB)\s*(\d{1,5})\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static bool IsS7Comm(ReaderRequest request)
    {
        var protocol = request.Text("protocol") ?? ProtocolS7CommPlus;
        if (protocol != ProtocolS7CommPlus && protocol != ProtocolS7Comm)
        {
            throw new ReaderArgumentException("protocol must be " + ProtocolS7CommPlus + " (S7-1200/1500, default) or " + ProtocolS7Comm
                + " (S7-300/400), not '" + protocol + "'.");
        }

        return protocol == ProtocolS7Comm;
    }

    /// <summary>
    /// Connects over S7CommPlus. An S7-300 or S7-400 refuses that connection with an error that does not tell why, so the
    /// address is asked over S7comm then and the error names the argument to pass.
    /// </summary>
    private static async Task<(S7CommPlusConnection Plc, int Attempts)> ConnectAsync(string host, S7CommPlusOptions options, CancellationToken cancellationToken)
    {
        using var gate = await ConnectGate.EnterAsync(host, options.Port, cancellationToken).ConfigureAwait(false);
        try
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return (await S7CommPlusConnection.ConnectAsync(host, options, cancellationToken).ConfigureAwait(false), attempt);
                }
                catch (PlcConnectionException ex) when (attempt < MaxConnectAttempts && IsSessionKeyRefused(ex))
                {
                    await Task.Delay(200, cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (PlcConnectionException ex) when (ex is not PlcAccessDeniedException && !cancellationToken.IsCancellationRequested)
        {
            if (await PortAnswersAsync(host, options.Port, cancellationToken).ConfigureAwait(false))
            {
                var family = await S7CommConnection.DetectFamilyAsync(
                    host,
                    new S7CommOptions { Port = options.Port, Timeout = TimeSpan.FromSeconds(3) },
                    cancellationToken).ConfigureAwait(false);
                if (family is not null and not S7CommFamily.S7_1200 and not S7CommFamily.S7_1500)
                {
                    throw new ReaderArgumentException("The CPU at " + host + " (" + FamilyText(family.Value)
                        + ") does not talk S7CommPlus but S7comm: pass protocol s7comm.");
                }
            }

            throw;
        }
    }

    /// <summary>Attempts to connect to a CPU without TLS that refuses the session key, see <see cref="IsSessionKeyRefused"/>.</summary>
    private const int MaxConnectAttempts = 4;

    /// <summary>
    /// An S7-1500 without TLS (up to firmware V2.8) refuses up to one or two of 100 connections with
    /// this error (measured with V2.5). Each connection has a random key, so the next one works. The keys come before any
    /// password: repeating counts as no wrong login.
    /// </summary>
    internal static bool IsSessionKeyRefused(Exception ex)
    {
        return ex is not PlcAccessDeniedException && ex.Message.Contains("Legacy auth refused by the CPU", StringComparison.Ordinal);
    }

    private static async Task<bool> PortAnswersAsync(string host, int port, CancellationToken cancellationToken)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(TimeSpan.FromSeconds(2));
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(host, port, stop.Token).ConfigureAwait(false);
            return true;
        }
        catch (Exception ex) when (ex is SocketException || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return false;
        }
    }

    internal static string FamilyText(S7CommFamily family)
    {
        return family switch
        {
            S7CommFamily.S7_300 => "S7-300",
            S7CommFamily.S7_400 => "S7-400",
            S7CommFamily.Et200Cpu => "ET 200 CPU",
            S7CommFamily.WinAc => "WinAC",
            S7CommFamily.S7_1200 => "S7-1200",
            S7CommFamily.S7_1500 => "S7-1500",
            _ => "other CPU with S7comm"
        };
    }

    private static async Task<JsonNode> RunS7CommAsync(string operation, string host, ReaderRequest request, CancellationToken cancellationToken)
    {
        if (request.Text("userName") != null)
        {
            throw new ReaderArgumentException("An S7-300/400 has no users: leave out userName; password is the password of the protection level.");
        }

        // Checked before the connection, as in RunAsync.
        if (operation is "readValues" or "watch")
        {
            Addresses(request);
        }

        using var project = ClassicProject(operation, request, cancellationToken);
        var options = new S7CommOptions
        {
            Port = (int)request.Number("port", 102, 1, 65535),
            Rack = (int)request.Number("rack", 0, 0, 7),
            Slot = request.Text("slot") == null ? null : (int)request.Number("slot", 2, 0, 31),
            Password = request.Raw("password"),
            Timeout = TimeSpan.FromSeconds(request.Number("requestTimeoutSeconds", 10, 1, 120))
        };
        await using var plc = await S7CommConnection.ConnectAsync(host, options, cancellationToken).ConfigureAwait(false);
        JsonObject data = operation switch
        {
            "status" => await ClassicStatusAsync(plc, cancellationToken).ConfigureAwait(false),
            "blocks" => await ClassicBlocksAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "blockSource" => await ClassicBlockSourceAsync(plc, request, project, cancellationToken).ConfigureAwait(false),
            "dbValues" => await ClassicDbValuesAsync(plc, request, project, cancellationToken).ConfigureAwait(false),
            "readValues" => await ClassicReadValuesAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "watch" => await ClassicWatchAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "diagnostics" => await ClassicDiagnosticsAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "alarms" => await ClassicAlarmsAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "hardware" => await ClassicHardwareAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "upload" => await ClassicUploadAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "monitorCheck" => await ClassicMonitorCheckAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "monitor" => await ClassicMonitorAsync(plc, request, cancellationToken).ConfigureAwait(false),
            _ => throw new ReaderArgumentException("Unknown online operation '" + operation + "'.")
        };
        data["connection"] = new JsonObject
        {
            ["host"] = plc.Host,
            ["port"] = options.Port,
            ["protocol"] = ProtocolS7Comm,
            ["rack"] = plc.Rack,
            ["slot"] = plc.Slot,
            ["family"] = FamilyText(plc.Family),
            ["encrypted"] = false,
            ["loggedIn"] = !string.IsNullOrEmpty(options.Password)
        };
        return data;
    }

    /// <summary>The STEP 7 V5 project of projectPath for the operations that use names; null without projectPath.</summary>
    private static Step7Project? ClassicProject(string operation, ReaderRequest request, CancellationToken cancellationToken)
    {
        var path = request.Text("projectPath");
        if (path == null)
        {
            return null;
        }

        if (operation is not ("blockSource" or "dbValues"))
        {
            throw new ReaderArgumentException("projectPath is used by blockSource and dbValues only.");
        }

        var project = Step7Project.Open(path, cancellationToken);
        try
        {
            // An unknown program is an error before the connection.
            ReaderStep7.Programs(project, request, cancellationToken);
            return project;
        }
        catch
        {
            project.Dispose();
            throw;
        }
    }

    /// <summary>The block of the project with the same type and number; an error when several S7 programs hold it.</summary>
    private static Step7Block? ProjectBlock(Step7Project? project, string type, int number, ReaderRequest request, CancellationToken cancellationToken)
    {
        if (project == null)
        {
            return null;
        }

        var found = ReaderStep7.Programs(project, request, cancellationToken)
            .Select(p => (Program: p, Block: p.Blocks.FirstOrDefault(b => b.Type == type && b.Number == number)))
            .Where(p => p.Block != null)
            .ToList();
        if (found.Count > 1)
        {
            throw new ReaderArgumentException(type + number + " is in several S7 programs of the project ("
                + string.Join(", ", found.Select(f => f.Program.Name)) + "): pass program.");
        }

        return found.Count == 1 ? found[0].Block : null;
    }

    private static string? LocalTime(DateTime? time)
    {
        return time?.ToString("yyyy-MM-ddTHH:mm:ss.fff", CultureInfo.InvariantCulture);
    }

    private static async Task<JsonObject> ClassicStatusAsync(S7CommConnection plc, CancellationToken cancellationToken)
    {
        var s = await plc.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        var result = new JsonObject
        {
            ["operatingState"] = s.OperatingState,
            ["isRunning"] = s.OperatingState == "RUN",
            ["modeSelector"] = s.ModeSelector,
            ["orderNumber"] = s.OrderNumber,
            ["serialNumber"] = Printable(s.SerialNumber),
            ["firmware"] = s.Firmware,
            ["hardwareVersion"] = s.HardwareVersion,
            ["protectionLevel"] = s.ProtectionLevel,
            ["configuredProtectionLevel"] = s.ConfiguredProtectionLevel,
            ["lastCycleMs"] = s.CycleTimeMs,
            ["shortestCycleMs"] = s.MinCycleTimeMs,
            ["longestCycleMs"] = s.MaxCycleTimeMs,
            ["stationName"] = Printable(s.StationName),
            ["moduleName"] = Printable(s.ModuleName),
            ["moduleType"] = Printable(s.ModuleType),
            ["plantDesignation"] = Printable(s.PlantDesignation),
            ["location"] = Printable(s.Location),
            ["memoryCardSerialNumber"] = Printable(s.MemoryCardSerialNumber),
            ["clock"] = LocalTime(s.Clock),
            ["leds"] = new JsonArray(s.Leds.Select(l => (JsonNode)new JsonObject { ["name"] = l.Name, ["on"] = l.On, ["flashing"] = l.Flashing }).ToArray()),
            ["memory"] = new JsonArray(s.Memory.Select(m => (JsonNode)new JsonObject
            {
                ["name"] = m.Name,
                ["size"] = m.Size,
                ["used"] = m.Used,
                ["largestFree"] = m.LargestFree
            }).ToArray())
        };
        AddProblems(result, s.Problems);
        return result;
    }

    private static void AddProblems(JsonObject result, IReadOnlyList<string> problems)
    {
        if (problems.Count > 0)
        {
            result["problems"] = new JsonArray(problems.Select(p => (JsonNode)p).ToArray());
        }
    }

    private static async Task<JsonObject> ClassicBlocksAsync(S7CommConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var all = await plc.GetBlocksAsync(request.Flag("includeSystemObjects"), cancellationToken).ConfigureAwait(false);
        var types = Types(request.Text("type"));
        var names = request.Text("name") is { } nameText ? NameSelector.Parse(nameText) : null;
        var selected = all
            .Where(b => types == null || types.Contains(b.Type))
            .Where(b => names == null || names.Matches(b.Type + b.Number))
            .ToList();
        var result = Page(selected, request, 500, b => DescribeClassicBlock(b.Type, b.Number, b.Language));
        result["byType"] = new JsonObject(all.GroupBy(b => b.Type).Select(g => new KeyValuePair<string, JsonNode?>(g.Key, g.Count())));
        return result;
    }

    private static JsonObject DescribeClassicBlock(string type, int number, string? language = null)
    {
        var node = new JsonObject
        {
            ["block"] = type + number.ToString(CultureInfo.InvariantCulture),
            ["type"] = type,
            ["number"] = number
        };
        if (!string.IsNullOrEmpty(language))
        {
            node["language"] = language;
        }

        return node;
    }

    private static async Task<List<S7CommBlock>> ResolveClassicBlocksAsync(
        S7CommConnection plc,
        ReaderRequest request,
        string[] allowedTypes,
        int max,
        CancellationToken cancellationToken)
    {
        var text = request.Text("block") ?? throw new ReaderArgumentException(
            "block is required: a block as type and number (e.g. " + allowedTypes[0] + "1); blocks lists them.");
        var all = await plc.GetBlocksAsync(allowedTypes.Intersect(SystemBlockTypes).Any(), cancellationToken).ConfigureAwait(false);
        return SelectClassicBlocks(all, text, allowedTypes, max);
    }

    /// <summary>
    /// The blocks that the argument names: type and number (FC100), a JSON array or list of those, or a wildcard on them
    /// (FC1*). A symbolic name is refused with the reason, because the CPU knows none.
    /// </summary>
    internal static List<S7CommBlock> SelectClassicBlocks(IReadOnlyList<S7CommBlock> all, string text, string[] allowedTypes, int max)
    {
        var selected = new List<S7CommBlock>();
        var missing = new List<string>();
        foreach (var part in SplitNames(text, "block"))
        {
            var name = part.Trim('"').Trim();
            var reference = ClassicBlockReference.Match(name);
            List<S7CommBlock> matches;
            if (reference.Success)
            {
                var type = reference.Groups[1].Value.ToUpperInvariant();
                if (Array.IndexOf(allowedTypes, type) < 0)
                {
                    throw new ReaderArgumentException(name + ": this operation takes " + string.Join(", ", allowedTypes) + " blocks.");
                }

                var number = int.Parse(reference.Groups[2].Value, CultureInfo.InvariantCulture);
                matches = all.Where(b => b.Type == type && b.Number == number).ToList();
            }
            else if (name.Contains('*') || name.Contains('?'))
            {
                var pattern = NameSelector.Parse(name);
                matches = all.Where(b => Array.IndexOf(allowedTypes, b.Type) >= 0 && pattern.Matches(b.Type + b.Number)).ToList();
            }
            else
            {
                throw new ReaderArgumentException("block '" + name + "' is no type and number: an S7-300/400 holds no block names. Pass e.g. "
                    + allowedTypes[0] + "1; TiaStep7Project(symbols) finds the number of a name in the STEP 7 V5 project.");
            }

            if (matches.Count == 0)
            {
                missing.Add(name);
            }

            selected.AddRange(matches.Where(m => !selected.Contains(m)));
        }

        if (missing.Count > 0 || selected.Count == 0)
        {
            throw new ReaderNotFoundException("No block '" + (missing.Count > 0 ? string.Join(", ", missing) : text) + "' in the CPU. "
                + string.Join(", ", allowedTypes) + " blocks: "
                + Preview(all.Where(b => Array.IndexOf(allowedTypes, b.Type) >= 0).Select(b => b.Type + b.Number)) + ".");
        }

        if (selected.Count > max)
        {
            throw new ReaderArgumentException("block names " + selected.Count + " blocks (" + Preview(selected.Select(b => b.Type + b.Number))
                + "); this operation takes " + (max == 1 ? "one." : "at most " + max + " per call. Narrow block."));
        }

        return selected;
    }

    private static async Task<JsonObject> ClassicBlockSourceAsync(S7CommConnection plc, ReaderRequest request, Step7Project? project, CancellationToken cancellationToken)
    {
        var mnemonics = ReaderStep7.Mnemonics(request);
        var blocks = await ResolveClassicBlocksAsync(plc, request, new[] { "OB", "FB", "FC", "DB", "SFC", "SFB" }, MaxBlocksPerCall, cancellationToken).ConfigureAwait(false);
        var items = new JsonArray();
        var failed = 0;
        foreach (var block in blocks)
        {
            var node = DescribeClassicBlock(block.Type, block.Number, block.Language);
            items.Add(node);
            Mc7Block online;
            try
            {
                online = await plc.ReadBlockAsync(block.Type, block.Number, cancellationToken).ConfigureAwait(false);
            }
            catch (PlcConnectionException ex) when (ex is not PlcAccessDeniedException && blocks.Count > 1)
            {
                node["error"] = ex.Message;
                failed++;
                continue;
            }

            DescribeHead(node, online);
            var offline = ProjectBlock(project, block.Type, block.Number, request, cancellationToken);
            if (project != null)
            {
                node["inProject"] = offline != null;
            }

            if (online.IsKnowHowProtected)
            {
                node["error"] = "The block is know-how protected.";
                failed++;
                continue;
            }

            if (offline != null && offline.Declaration.Length > 0)
            {
                node["declaration"] = ReaderStep7.Lines(offline.Declaration);
            }

            if (block.Type == "DB")
            {
                node["note"] = "A data block has no statements; dbValues reads its current values.";
                continue;
            }

            var source = (offline != null ? offline.WithOnlineCode(online) : Step7Block.FromMc7(online)).ToText(mnemonics);
            node["source"] = source;
            node["lines"] = source.TrimEnd('\n').Split('\n').Length;
        }

        return new JsonObject { ["count"] = items.Count, ["failed"] = failed, ["items"] = items };
    }

    private static void DescribeHead(JsonObject node, Mc7Block block)
    {
        void Add(string key, string value)
        {
            if (Printable(value) is { } text)
            {
                node[key] = text;
            }
        }

        Add("headerName", block.Name);
        Add("family", block.Family);
        Add("author", block.Author);
        Add("version", block.Version);
        node["codeModified"] = LocalTime(block.CodeTimestamp);
        node["interfaceModified"] = LocalTime(block.InterfaceTimestamp);
        node["codeLength"] = block.Mc7Length;
        node["knowHowProtected"] = block.IsKnowHowProtected;
    }

    /// <summary>
    /// The current data of one data block: with the project laid out along the declaration, else as rows of 16 bytes,
    /// because the CPU holds no variable names.
    /// </summary>
    private static async Task<JsonObject> ClassicDbValuesAsync(S7CommConnection plc, ReaderRequest request, Step7Project? project, CancellationToken cancellationToken)
    {
        var names = request.Text("name") is { } nameText ? NameSelector.Parse(nameText) : null;
        if (names != null && project == null)
        {
            throw new ReaderArgumentException("name needs projectPath: the CPU holds no variable names, only the STEP 7 V5 project does.");
        }

        var block = (await ResolveClassicBlocksAsync(plc, request, new[] { "DB" }, 1, cancellationToken).ConfigureAwait(false))[0];
        var offline = ProjectBlock(project, "DB", block.Number, request, cancellationToken);
        if (project != null && offline == null)
        {
            throw new ReaderNotFoundException("DB" + block.Number + " is in the CPU, but not in the project '" + project.Info.Name
                + "'. Leave out projectPath to read its bytes, or pass the program that holds it.");
        }

        var data = await plc.ReadDataBlockAsync(block.Number, cancellationToken).ConfigureAwait(false);
        JsonObject result;
        if (offline != null)
        {
            var values = offline.ValuesOf(data);
            result = Page(values.Where(v => names == null || names.Matches(v.Name)).ToList(), request, 500, ReaderStep7.DescribeValue);
            result["variableCount"] = values.Count;
        }
        else
        {
            var rows = Enumerable.Range(0, (data.Length + HexRowBytes - 1) / HexRowBytes).ToList();
            result = Page(rows, request, 500, row => new JsonObject
            {
                ["address"] = "DB" + block.Number + ".DBB" + (row * HexRowBytes),
                ["bytes"] = string.Join(" ", data.Skip(row * HexRowBytes).Take(HexRowBytes).Select(b => b.ToString("X2", CultureInfo.InvariantCulture)))
            });
            result["note"] = "Bytes in hexadecimal digits: the CPU holds no names and types. Pass projectPath (STEP 7 V5 project) for "
                + "variables with values, or read single addresses with readValues (DB1.DBD4:REAL).";
        }

        result["block"] = DescribeClassicBlock("DB", block.Number, block.Language);
        result["byteCount"] = data.Length;
        return result;
    }

    /// <summary>variables with protocol s7comm: absolute addresses.</summary>
    private static List<string> Addresses(ReaderRequest request)
    {
        if (request.Text("variables") == null)
        {
            throw new ReaderArgumentException("variables is required: absolute addresses such as [\"MW10\",\"DB1.DBD4:REAL\"].");
        }

        // An address with a leading % is the TIA Portal notation of the same address.
        return Variables(request.Text("variables")).Select(a => a.TrimStart('%')).ToList();
    }

    private static void ThrowWhenNothingWasRead(IReadOnlyList<S7CommValue> values)
    {
        if (values.Count > 0 && values.All(v => v.Error != null))
        {
            throw new ReaderNotFoundException("No address could be read: "
                + string.Join("; ", values.Take(5).Select(v => v.Address + ": " + v.Error)) + "." + AddressAdvice);
        }
    }

    private static string? AddressType(string address)
    {
        var colon = address.IndexOf(':');
        return colon < 0 ? null : address.Substring(colon + 1).Trim().ToUpperInvariant();
    }

    private static async Task<JsonObject> ClassicReadValuesAsync(S7CommConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var values = await plc.ReadValuesAsync(Addresses(request), cancellationToken).ConfigureAwait(false);
        ThrowWhenNothingWasRead(values);
        var result = new JsonObject { ["count"] = values.Count };
        result["failed"] = values.Count(v => v.Error != null);
        result["items"] = new JsonArray(values.Select(v => (JsonNode)DescribeClassicValue(v)).ToArray());
        return result;
    }

    private static JsonObject DescribeClassicValue(S7CommValue value)
    {
        var node = new JsonObject { ["name"] = value.Address };
        if (AddressType(value.Address) is { } type)
        {
            node["dataType"] = type;
        }

        node["value"] = value.Value;
        if (value.Error != null)
        {
            node["error"] = value.Error;
        }

        return node;
    }

    /// <summary>
    /// watch: the addresses are read every cycleMs (these CPUs do not report changes themselves); mode changes returns
    /// what differs from the reading before, mode samples every reading.
    /// </summary>
    private static async Task<JsonObject> ClassicWatchAsync(S7CommConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var addresses = Addresses(request);
        var everySample = SamplesMode(request);
        var (duration, cycle, max) = WatchLimits(request);
        var samples = new SampleTable();
        var changes = new JsonArray();
        IReadOnlyList<S7CommValue> last = Array.Empty<S7CommValue>();
        var truncated = false;
        var clock = Stopwatch.StartNew();
        var due = TimeSpan.Zero;
        while (!truncated)
        {
            var values = await plc.ReadValuesAsync(addresses, cancellationToken).ConfigureAwait(false);
            var now = DateTime.UtcNow;
            var atMs = clock.ElapsedMilliseconds;
            if (last.Count == 0)
            {
                ThrowWhenNothingWasRead(values);
            }

            if (everySample)
            {
                samples.Add(now, values.Select(v => new SampleTable.Cell(v.Address, AddressType(v.Address), v.Value, v.Error)).ToList());
                truncated = samples.Count >= max;
            }
            else
            {
                for (var i = 0; i < values.Count; i++)
                {
                    if (last.Count > 0 && values[i].Value == last[i].Value && values[i].Error == last[i].Error)
                    {
                        continue;
                    }

                    if (changes.Count >= max)
                    {
                        truncated = true;
                        break;
                    }

                    var node = DescribeClassicValue(values[i]);
                    node["timestampUtc"] = now.ToString("O", CultureInfo.InvariantCulture);
                    node["atMs"] = atMs;
                    changes.Add(node);
                }
            }

            last = values;

            // The next reading at the next multiple of the cycle; readings missed by a slow answer are not made up for.
            do
            {
                due += cycle;
            }
            while (due < clock.Elapsed);
            if (due > duration)
            {
                break;
            }

            if (!truncated)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(Math.Max(0, (due - clock.Elapsed).TotalMilliseconds)), cancellationToken).ConfigureAwait(false);
            }
        }

        if (everySample)
        {
            return samples.ToJson(duration, cycle, max);
        }

        var result = new JsonObject
        {
            ["durationSeconds"] = Math.Round(clock.Elapsed.TotalSeconds, 1),
            ["cycleMs"] = (long)cycle.TotalMilliseconds,
            ["variableCount"] = addresses.Count,
            ["changeCount"] = changes.Count,
            ["latest"] = new JsonArray(last.Select(v => (JsonNode)DescribeClassicValue(v)).ToArray()),
            ["changes"] = changes
        };
        if (truncated)
        {
            result["truncated"] = true;
            result["note"] = "maxChanges was reached before durationSeconds passed; latest holds the last value of every variable.";
        }

        return result;
    }

    private static async Task<JsonObject> ClassicDiagnosticsAsync(S7CommConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var entries = await plc.GetDiagnosticsAsync(cancellationToken).ConfigureAwait(false);
        return Page(entries.ToList(), request, 50, e =>
        {
            var node = new JsonObject
            {
                ["index"] = e.Index,
                ["timestamp"] = LocalTime(e.Timestamp),
                ["eventId"] = "16#" + e.EventId.ToString("X4", CultureInfo.InvariantCulture)
            };
            if (e.IsIncoming.HasValue)
            {
                node["direction"] = e.IsIncoming.Value ? "incoming" : "outgoing";
            }

            node["text"] = e.Text;
            node["info"] = e.Info;
            return node;
        });
    }

    private static async Task<JsonObject> ClassicAlarmsAsync(S7CommConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var alarms = await plc.GetAlarmsAsync(cancellationToken).ConfigureAwait(false);
        var result = Page(alarms.ToList(), request, 200, a => new JsonObject
        {
            ["alarmId"] = "16#" + a.EventId.ToString("X8", CultureInfo.InvariantCulture),
            ["active"] = a.IsActive,
            ["acknowledged"] = a.IsAcknowledged,
            ["coming"] = LocalTime(a.Coming),
            ["comingValue"] = a.ComingValue,
            ["going"] = LocalTime(a.Going),
            ["goingValue"] = a.GoingValue
        });
        result["note"] = "Messages of ALARM_S, ALARM_SQ, ALARM_D and ALARM_DQ. Their texts are only in the project, not in the CPU.";
        return result;
    }

    private static async Task<JsonObject> ClassicHardwareAsync(S7CommConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var station = await plc.GetStationAsync(cancellationToken).ConfigureAwait(false);
        var modules = 0;
        var faults = new JsonArray();
        void Check(string path, string state)
        {
            modules++;
            if (!string.IsNullOrEmpty(state) && !string.Equals(state, "OK", StringComparison.OrdinalIgnoreCase))
            {
                faults.Add(new JsonObject { ["path"] = path, ["state"] = state });
            }
        }

        foreach (var rack in station.Racks)
        {
            foreach (var module in rack.Modules)
            {
                Check("rack " + rack.Number + " / slot " + module.Position + " " + module.Kind, module.State);
            }
        }

        foreach (var subsystem in station.Subsystems)
        {
            foreach (var device in subsystem.Stations)
            {
                var path = subsystem.Name + " / " + (device.Name.Length > 0 ? device.Name + " (" + device.Number + ")" : "station " + device.Number);
                Check(path, device.State);
                foreach (var module in device.Modules)
                {
                    Check(path + " / slot " + module.Position, module.State);
                }
            }
        }

        var result = new JsonObject { ["moduleCount"] = modules, ["faultCount"] = faults.Count, ["faults"] = faults };
        if (!request.Flag("onlyFaults"))
        {
            result["station"] = station.ToJson();
        }

        return result;
    }

    private static async Task<JsonObject> ClassicUploadAsync(S7CommConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var targetPath = request.Text("targetPath") ?? throw new ReaderArgumentException("upload needs targetPath, the folder for the program files.");
        var upload = await plc.UploadProgramAsync(Path.GetFullPath(targetPath), null, cancellationToken).ConfigureAwait(false);
        var result = new JsonObject
        {
            ["targetPath"] = upload.Folder,
            ["index"] = Path.Combine(upload.Folder, "index.json"),
            ["blocks"] = upload.Blocks.Count,
            ["failed"] = upload.Problems.Count,
            ["files"] = "<block>.mc7 (the block as the CPU holds it) and <block>.awl (statements of a code block)"
        };
        AddProblems(result, upload.Problems);
        return result;
    }

    private static async Task<JsonObject> ClassicMonitorCheckAsync(S7CommConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var blocks = await ResolveClassicBlocksAsync(plc, request, CodeBlockTypes, MaxBlocksPerCall, cancellationToken).ConfigureAwait(false);
        var items = new JsonArray();
        foreach (var block in blocks)
        {
            var assessment = await plc.AssessBlockMonitoringAsync(block.Type, block.Number, S7CommStatusRegisters.Accumulators, cancellationToken).ConfigureAwait(false);
            var node = DescribeClassicBlock(block.Type, block.Number, block.Language);
            node["canMonitor"] = assessment.Possible;
            node["reason"] = assessment.Reason;
            node["statementCount"] = assessment.Statements;
            node["parts"] = assessment.Parts;
            node["operatingState"] = assessment.OperatingState;
            node["cycleMs"] = assessment.CycleTimeMs;
            items.Add(node);
        }

        return new JsonObject { ["count"] = items.Count, ["items"] = items };
    }

    /// <summary>callInstance with protocol s7comm: DB18 or DI18 (open instance data block), or the callers FC123,FB10,OB1.</summary>
    internal static S7CommCallEnvironment? CallEnvironment(string? callInstance)
    {
        if (callInstance == null)
        {
            return null;
        }

        var parts = SplitNames(callInstance, "callInstance").Select(p => p.Replace(" ", string.Empty).ToUpperInvariant()).ToList();
        if (parts.Count == 1 && Regex.Match(parts[0], @"^D[BI](\d{1,5})$") is { Success: true } instance)
        {
            return new S7CommCallEnvironment { InstanceDataBlock = int.Parse(instance.Groups[1].Value, CultureInfo.InvariantCulture) };
        }

        if (parts.Count > 0 && parts.All(p => Regex.IsMatch(p, @"^(OB|FB|FC)\d{1,5}$")))
        {
            return new S7CommCallEnvironment { CallPath = parts };
        }

        throw new ReaderArgumentException("callInstance must be the instance data block (DB18) or the calling blocks, the direct caller first "
            + "(FC123,FB10,OB1), not '" + callInstance + "'.");
    }

    private static async Task<JsonObject> ClassicMonitorAsync(S7CommConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var environment = CallEnvironment(request.Text("callInstance"));
        var structured = Detail(request, "text", "text", "structured") == "structured";
        var wanted = (int)request.Number("samples", 1, 1, 50);
        var limit = TimeSpan.FromSeconds(request.Number("sampleTimeoutSeconds", 5, 1, 120));
        var block = (await ResolveClassicBlocksAsync(plc, request, CodeBlockTypes, 1, cancellationToken).ConfigureAwait(false))[0];
        var statements = (await plc.ReadBlockAsync(block.Type, block.Number, cancellationToken).ConfigureAwait(false)).Decode();
        var samples = new JsonArray();
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(limit);
        try
        {
            await foreach (var status in plc.MonitorBlockAsync(
                block.Type, block.Number, 0, null, S7CommStatusRegisters.Accumulators, null, environment, stop.Token).ConfigureAwait(false))
            {
                // Without lines the block did not run; the library reports that about once a second.
                if (status.Lines.Count == 0)
                {
                    continue;
                }

                samples.Add(DescribeBlockStatus(status, statements, samples.Count + 1, structured));
                if (samples.Count >= wanted)
                {
                    break;
                }

                stop.CancelAfter(limit);
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // sampleTimeoutSeconds is over.
        }

        cancellationToken.ThrowIfCancellationRequested();
        var result = DescribeClassicBlock(block.Type, block.Number, block.Language);
        result["sampleCount"] = samples.Count;
        result["samples"] = samples;
        if (samples.Count < wanted)
        {
            result["ended"] = samples.Count == 0
                ? "The block was not executed within sampleTimeoutSeconds (" + (int)limit.TotalSeconds + " s): it is not called"
                    + (environment == null ? string.Empty : " in this call environment") + ", or the CPU is not in RUN."
                : "The block was not executed again within sampleTimeoutSeconds.";
        }

        return result;
    }

    private static JsonObject DescribeBlockStatus(S7CommBlockStatus status, IReadOnlyList<Mc7Statement> statements, int number, bool structured)
    {
        // A statement in a loop runs several times in a cycle: its last state stands in the text, all states in lines[].
        var last = new Dictionary<int, S7CommStatusLine>();
        foreach (var line in status.Lines)
        {
            last[line.Address] = line;
        }

        var text = new StringBuilder("addr  statement                      RLO STA ACCU1        ACCU2\n");
        foreach (var statement in statements)
        {
            text.Append(statement.Offset.ToString("X4", CultureInfo.InvariantCulture)).Append("  ");
            if (last.TryGetValue(statement.Offset, out var line))
            {
                text.Append(statement.ToString().PadRight(30)).Append(line.Rlo ? " 1  " : " 0  ").Append(line.Sta ? " 1  " : " 0  ")
                    .Append(Register(line.Accumulator1)).Append("  ").Append(Register(line.Accumulator2));
            }
            else
            {
                text.Append(statement);
            }

            text.Append('\n');
        }

        var node = new JsonObject
        {
            ["number"] = number,
            ["time"] = DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture),
            ["text"] = text.ToString()
        };
        if (structured)
        {
            var byOffset = statements.DistinctBy(s => s.Offset).ToDictionary(s => s.Offset, s => s.ToString());
            node["lines"] = new JsonArray(status.Lines.Select(l => (JsonNode)new JsonObject
            {
                ["address"] = l.Address,
                ["statement"] = byOffset.TryGetValue(l.Address, out var statement) ? statement : null,
                ["rlo"] = l.Rlo,
                ["sta"] = l.Sta,
                ["accu1"] = Register(l.Accumulator1),
                ["accu2"] = Register(l.Accumulator2)
            }).ToArray());
        }

        return node;
    }

    private static string Register(uint? value)
    {
        return value.HasValue ? "16#" + value.Value.ToString("X8", CultureInfo.InvariantCulture) : "-";
    }
}
