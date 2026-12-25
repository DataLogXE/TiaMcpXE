// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using OpenPEData.Online;
using OpenPEData.Online.S7CommPlus;

namespace TiaMcpXE.OfflineReader;

/// <summary>
/// The operations of TiaPlcOnline: a direct connection to a CPU with OpenPEData.Online, without TIA Portal: S7CommPlus for
/// an S7-1200 or S7-1500 (this file), S7comm for an S7-300 or S7-400 (protocol s7comm, ReaderOnline.S7Comm.cs). Every
/// call opens its own connection, runs one operation and closes the connection again, so nothing stays open in the CPU.
/// The connection only reads unless the request carries allowWrite (writeValues) or allowStateChange (setOperatingState).
/// </summary>
internal static partial class ReaderOnline
{
    /// <summary>Prefix of the online operations in a request (online.status, online.blocks ...).</summary>
    public const string Prefix = "online.";

    private const int MaxBlocksPerCall = 20;
    private const int MaxVariablesPerCall = 200;
    private static readonly string[] BlockTypes = { "OB", "FB", "FC", "DB", "UDT" };
    private static readonly string[] CodeBlockTypes = { "OB", "FB", "FC" };
    private static readonly Regex BlockReference = new Regex(@"^\s*(OB|FB|FC|DB|UDT)\s*(\d+)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static bool Handles(string operation)
    {
        return operation.StartsWith(Prefix, StringComparison.Ordinal);
    }

    public static void Run(ReaderRequest request, JsonObject response, CancellationToken cancellationToken)
    {
        var operation = request.Operation.Substring(Prefix.Length);
        response["file"] = null;
        response["readState"] = null;
        if (operation == "blockFiles")
        {
            response["data"] = BlockFilesOf(request);
            return;
        }

        response["data"] = RunAsync(operation, request, cancellationToken).GetAwaiter().GetResult();
    }

    private static async Task<JsonNode> RunAsync(string operation, ReaderRequest request, CancellationToken cancellationToken)
    {
        // Checked before the connection: an unknown operation or a missing permission must not open a session in the CPU.
        if (Array.IndexOf(Operations, operation) < 0)
        {
            throw new ReaderArgumentException("Unknown online operation '" + operation + "'. Operations: " + string.Join(", ", Operations) + ".");
        }

        var classic = IsS7Comm(request);
        if (classic && Array.IndexOf(S7CommOperations, operation) < 0)
        {
            throw new ReaderArgumentException(operation + " is not available with protocol s7comm (S7-300/400), which only reads. Operations: "
                + string.Join(", ", S7CommOperations) + ".");
        }

        var host = request.Text("host") ?? throw new ReaderArgumentException("host is required: the IPv4 address or host name of the CPU.");
        var allowWrite = operation == "writeValues";
        var allowStateChange = operation == "setOperatingState";
        if (allowWrite && !request.Flag("allowWrite"))
        {
            throw new ReaderArgumentException("writeValues changes values in the running CPU: pass allowWrite true to confirm. Nothing was written.");
        }

        if (allowStateChange && !request.Flag("allowStateChange"))
        {
            throw new ReaderArgumentException("setOperatingState switches the CPU to RUN or STOP: pass allowStateChange true to confirm. Nothing was changed.");
        }

        // Arguments that need no CPU are checked before the connection, so a mistake costs no session in the CPU.
        if (allowStateChange)
        {
            RequestedState(request);
        }
        else if (allowWrite)
        {
            Values(request.Text("values"));
        }

        if (classic)
        {
            return await RunS7CommAsync(operation, host, request, cancellationToken).ConfigureAwait(false);
        }

        if (request.Text("rack") != null || request.Text("slot") != null || request.Text("projectPath") != null)
        {
            throw new ReaderArgumentException("rack, slot and projectPath belong to protocol s7comm (S7-300/400); leave them out for an S7-1200 or S7-1500.");
        }

        var options = new S7CommPlusOptions
        {
            Port = (int)request.Number("port", 102, 1, 65535),
            Password = request.Raw("password"),
            UserName = request.Text("userName"),
            Timeout = TimeSpan.FromSeconds(request.Number("requestTimeoutSeconds", 10, 1, 120)),
            AllowWrite = allowWrite,
            AllowStateChange = allowStateChange
        };

        var (connected, attempts) = await ConnectAsync(host, options, cancellationToken).ConfigureAwait(false);
        await using var plc = connected;
        JsonObject data = operation switch
        {
            "status" => await StatusAsync(plc, cancellationToken).ConfigureAwait(false),
            "blocks" => await BlocksAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "blockSource" => await BlockSourceAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "blockNetworks" => await BlockNetworksAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "dbValues" => await DbValuesAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "tags" => await TagsAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "readValues" => await ReadValuesAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "watch" => await WatchAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "writeValues" => await WriteValuesAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "setOperatingState" => await SetOperatingStateAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "diagnostics" => await DiagnosticsAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "alarms" => await AlarmsAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "hardware" => await HardwareAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "profinet" => await ProfinetAsync(plc, cancellationToken).ConfigureAwait(false),
            "upload" => await UploadAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "monitorCheck" => await MonitorCheckAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "callPaths" => await CallPathsAsync(plc, request, cancellationToken).ConfigureAwait(false),
            "monitor" => await MonitorAsync(plc, request, cancellationToken).ConfigureAwait(false),
            _ => throw new ReaderArgumentException("Unknown online operation '" + operation + "'.")
        };
        data["connection"] = new JsonObject
        {
            ["host"] = plc.Host,
            ["port"] = options.Port,
            ["encrypted"] = plc.IsEncrypted,
            ["loggedIn"] = !string.IsNullOrEmpty(options.Password)
        };
        if (attempts > 1)
        {
            data["connection"]!["attempts"] = attempts;
        }

        return data;
    }

    /// <summary>The operations that connect to a CPU (blockFiles reads files instead).</summary>
    internal static readonly string[] Operations =
    {
        "status", "blocks", "blockSource", "blockNetworks", "dbValues", "tags", "readValues", "watch", "writeValues",
        "setOperatingState", "diagnostics", "alarms", "hardware", "profinet", "upload", "monitorCheck", "callPaths", "monitor"
    };

    private static async Task<JsonObject> StatusAsync(S7CommPlusConnection plc, CancellationToken cancellationToken)
    {
        var status = await plc.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        return DescribeStatus(status);
    }

    private static JsonObject DescribeStatus(PlcStatus status)
    {
        return new JsonObject
        {
            ["operatingState"] = status.OperatingState,
            ["isRunning"] = status.IsRunning,
            ["orderNumber"] = status.OrderNumber,
            ["serialNumber"] = status.SerialNumber,
            ["firmware"] = status.Firmware,
            ["hardwareVersion"] = status.HardwareVersion,
            ["protectionLevel"] = status.ProtectionLevel,
            ["lastCycleMs"] = Milliseconds(status.LastCycle),
            ["shortestCycleMs"] = Milliseconds(status.ShortestCycle),
            ["longestCycleMs"] = Milliseconds(status.LongestCycle)
        };
    }

    private static JsonNode? Milliseconds(TimeSpan? span)
    {
        return span.HasValue ? Math.Round(span.Value.TotalMilliseconds, 3) : null;
    }

    private static async Task<JsonObject> BlocksAsync(S7CommPlusConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var all = await plc.GetBlocksAsync(request.Flag("includeSystemObjects"), cancellationToken).ConfigureAwait(false);
        var types = Types(request.Text("type"));
        var names = request.Text("name") is { } nameText ? NameSelector.Parse(nameText) : null;
        var selected = all
            .Where(b => types == null || types.Contains(b.Type))
            .Where(b => names == null || names.Matches(b.Name))
            .ToList();
        var result = Page(selected, request, 500, b => DescribeBlock(b));
        result["byType"] = new JsonObject(all.GroupBy(b => b.Type).Select(g => new KeyValuePair<string, JsonNode?>(g.Key, g.Count())));
        return result;
    }

    private static HashSet<string>? Types(string? text)
    {
        var list = ReaderObjects.SplitList(text, "type");
        return list == null ? null : new HashSet<string>(list.Select(t => t.ToUpperInvariant()), StringComparer.Ordinal);
    }

    private static JsonObject DescribeBlock(OnlineBlock block)
    {
        var node = new JsonObject
        {
            ["block"] = block.Type + block.Number.ToString(CultureInfo.InvariantCulture),
            ["type"] = block.Type,
            ["number"] = block.Number,
            ["name"] = block.Name
        };
        if (!string.IsNullOrEmpty(block.Comment))
        {
            node["comment"] = block.Comment;
        }

        return node;
    }

    private static async Task<JsonObject> BlockSourceAsync(S7CommPlusConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var blocks = await ResolveBlocksAsync(plc, request, BlockTypes, MaxBlocksPerCall, cancellationToken).ConfigureAwait(false);
        var items = new JsonArray();
        var failed = 0;
        foreach (var block in blocks)
        {
            var source = await plc.ReadBlockSourceAsync(block.Type, block.Number, cancellationToken).ConfigureAwait(false);
            var node = DescribeBlock(source.Block);
            node["knowHowProtected"] = source.IsKnowHowProtected;
            if (source.Source != null)
            {
                node["source"] = source.Source;
                node["lines"] = source.Source.Split('\n').Length;
            }
            else
            {
                node["error"] = source.Error;
                failed++;
            }

            items.Add(node);
        }

        return new JsonObject { ["count"] = items.Count, ["failed"] = failed, ["items"] = items };
    }

    private static async Task<JsonObject> BlockNetworksAsync(S7CommPlusConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var full = Detail(request, "full") == "full";
        var block = (await ResolveBlocksAsync(plc, request, CodeBlockTypes, 1, cancellationToken).ConfigureAwait(false))[0];
        var networks = await plc.ReadBlockNetworksAsync(block.Type, block.Number, cancellationToken).ConfigureAwait(false);
        return DescribeNetworks(networks, full);
    }

    /// <summary>
    /// True for a network without program: the CPU stores it as a Network element without content (an element without
    /// content or an ExtensionDataBags entry beside it does not count).
    /// </summary>
    private static bool IsEmptyNetwork(string xml)
    {
        try
        {
            return XElement.Parse(xml).Elements()
                .Where(e => e.Name.LocalName != "ExtensionDataBags")
                .All(e => !e.HasElements && string.IsNullOrWhiteSpace(e.Value));
        }
        catch (XmlException)
        {
            return false;
        }
    }

    private static JsonObject DescribeNetworks(OnlineBlockNetworks networks, bool full)
    {
        var node = DescribeBlock(networks.Block);
        node["networkCount"] = networks.Networks.Count;
        node["networks"] = new JsonArray(networks.Networks.Select(n =>
        {
            var network = new JsonObject { ["number"] = n.Number, ["language"] = n.Language };
            if (!string.IsNullOrEmpty(n.Title))
            {
                network["title"] = n.Title;
            }

            if (!string.IsNullOrEmpty(n.Comment))
            {
                network["comment"] = n.Comment;
            }

            if (IsEmptyNetwork(n.Xml))
            {
                network["empty"] = true;
            }

            if (full)
            {
                network["xml"] = n.Xml;
            }

            return (JsonNode)network;
        }).ToArray());
        if (full)
        {
            node["operands"] = new JsonObject(networks.Operands.Select(o =>
            {
                var operand = new JsonObject { ["name"] = o.Value.Name };
                if (o.Value.Address != null)
                {
                    operand["address"] = o.Value.Address;
                }

                if (o.Value.Constant != null)
                {
                    operand["constant"] = o.Value.Constant;
                }

                if (o.Value.IsBool)
                {
                    operand["isBool"] = true;
                }

                return new KeyValuePair<string, JsonNode?>(o.Key, operand);
            }));
        }

        return node;
    }

    private static async Task<JsonObject> DbValuesAsync(S7CommPlusConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var block = (await ResolveBlocksAsync(plc, request, new[] { "DB" }, 1, cancellationToken).ConfigureAwait(false))[0];
        var values = await plc.ReadDbValuesAsync(block.Number, cancellationToken).ConfigureAwait(false);
        var names = request.Text("name") is { } nameText ? NameSelector.Parse(nameText) : null;
        var selected = values.Variables.Where(v => names == null || names.Matches(v.Name)).ToList();
        var result = Page(selected, request, 500, v => DescribeVariable(v));
        result["block"] = DescribeBlock(values.Block);
        result["variableCount"] = values.Variables.Count;
        if (values.Problems.Count > 0)
        {
            result["problems"] = new JsonArray(values.Problems.Select(p => (JsonNode)p).ToArray());
        }

        return result;
    }

    private static async Task<JsonObject> TagsAsync(S7CommPlusConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var tags = await plc.ReadTagsAsync(request.Flag("withValues", true), cancellationToken).ConfigureAwait(false);
        var names = request.Text("name") is { } nameText ? NameSelector.Parse(nameText) : null;
        var selected = tags.Where(t => names == null || names.Matches(t.Name)).ToList();
        var result = Page(selected, request, 500, v => DescribeVariable(v));
        result["tagCount"] = tags.Count;
        return result;
    }

    private static JsonObject DescribeVariable(OnlineVariable variable)
    {
        var node = new JsonObject { ["name"] = variable.Name, ["dataType"] = variable.DataType };
        if (variable.Address != null)
        {
            node["address"] = variable.Address;
        }

        node["value"] = variable.Value;
        return node;
    }

    /// <summary>The current values of the variables, read once.</summary>
    private static async Task<JsonObject> ReadValuesAsync(S7CommPlusConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var values = await plc.ReadValuesAsync(Variables(request.Text("variables")), cancellationToken).ConfigureAwait(false);
        ThrowWhenNothingWasFound(values);
        var result = new JsonObject { ["count"] = values.Count };
        result["failed"] = values.Count(v => !v.Succeeded);
        result["items"] = new JsonArray(values.Select(v =>
        {
            var node = new JsonObject { ["name"] = v.Name };
            if (!string.IsNullOrEmpty(v.DataType))
            {
                node["dataType"] = v.DataType;
            }

            node["value"] = v.Succeeded ? v.Text : null;
            if (!v.Succeeded)
            {
                node["error"] = IsUnknownVariable(v.Error) ? v.Error!.TrimEnd() + UnknownVariableAdvice : v.Error;
            }

            return (JsonNode)node;
        }).ToArray());
        return result;
    }

    /// <summary>One wrong name among others is an entry with an error; when no name is known the call fails.</summary>
    private static void ThrowWhenNothingWasFound(IReadOnlyList<OnlineValue> values)
    {
        if (values.Count > 0 && values.All(v => !v.Succeeded && IsUnknownVariable(v.Error)))
        {
            throw new ReaderNotFoundException(string.Join(" ", values.Take(5).Select(v => v.Error!.TrimEnd())) + UnknownVariableAdvice);
        }
    }

    /// <summary>True when the library could not resolve a variable name (not a connection problem).</summary>
    internal static bool IsUnknownVariable(PlcConnectionException ex)
    {
        return IsUnknownVariable(ex.Message);
    }

    internal static bool IsUnknownVariable(string? message)
    {
        return message != null
            && message.Contains("not found", StringComparison.OrdinalIgnoreCase)
            && !message.Contains("dictionar", StringComparison.OrdinalIgnoreCase);
    }

    private const string UnknownVariableAdvice =
        " A name or an address (%M10.0) works only for a declared PLC tag: tags lists them; dbValues lists the variables of a data block.";

    private static string UnknownVariableText(PlcConnectionException ex)
    {
        return ex.Message.TrimEnd() + UnknownVariableAdvice;
    }

    private static ReaderNotFoundException UnknownVariable(PlcConnectionException ex)
    {
        return new ReaderNotFoundException(UnknownVariableText(ex));
    }

    private static async Task<JsonObject> WatchAsync(S7CommPlusConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        if (SamplesMode(request))
        {
            return await SampleValuesAsync(plc, request, cancellationToken).ConfigureAwait(false);
        }

        var variables = Variables(request.Text("variables"));
        var (duration, cycle, maxChanges) = WatchLimits(request);
        var changes = new JsonArray();
        var latest = new Dictionary<string, OnlineValueChange>(StringComparer.Ordinal);
        var order = new List<string>();
        var truncated = false;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(duration);
        var started = DateTime.UtcNow;
        try
        {
            await foreach (var change in plc.WatchAsync(variables, cycle, stop.Token).ConfigureAwait(false))
            {
                if (!latest.ContainsKey(change.Name))
                {
                    order.Add(change.Name);
                }

                latest[change.Name] = change;
                if (changes.Count >= maxChanges)
                {
                    truncated = true;
                    stop.Cancel();
                    continue;
                }

                var node = DescribeChange(change, withTime: true);
                node["atMs"] = (long)(DateTime.UtcNow - started).TotalMilliseconds;
                changes.Add(node);
            }
        }
        catch (PlcConnectionException ex) when (IsUnknownVariable(ex))
        {
            throw UnknownVariable(ex);
        }

        cancellationToken.ThrowIfCancellationRequested();
        var result = new JsonObject
        {
            ["durationSeconds"] = Math.Round((DateTime.UtcNow - started).TotalSeconds, 1),
            ["cycleMs"] = (long)cycle.TotalMilliseconds,
            ["variableCount"] = order.Count,
            ["changeCount"] = changes.Count,
            ["latest"] = new JsonArray(order.Select(n => (JsonNode)DescribeChange(latest[n], withTime: false)).ToArray()),
            ["changes"] = changes
        };
        if (truncated)
        {
            result["truncated"] = true;
            result["note"] = "maxChanges was reached before durationSeconds passed; latest holds the last value of every variable.";
        }

        return result;
    }

    /// <summary>mode of watch: changes (default, only what changed) or samples (every reading at the fixed interval cycleMs).</summary>
    private static bool SamplesMode(ReaderRequest request)
    {
        var mode = request.Text("mode") ?? "changes";
        if (mode != "changes" && mode != "samples")
        {
            throw new ReaderArgumentException("mode must be changes or samples, not '" + mode + "'.");
        }

        return mode == "samples";
    }

    private static (TimeSpan Duration, TimeSpan Cycle, int Max) WatchLimits(ReaderRequest request)
    {
        return (TimeSpan.FromSeconds(request.Number("durationSeconds", 5, 1, 300)),
            TimeSpan.FromMilliseconds(request.Number("cycleMs", 500, 100, 60000)),
            (int)request.Number("maxChanges", 1000, 1, 100000));
    }

    /// <summary>watch with mode samples: all variables read at a fixed interval, one row of values per reading.</summary>
    private static async Task<JsonObject> SampleValuesAsync(S7CommPlusConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var variables = Variables(request.Text("variables"));
        var (duration, cycle, max) = WatchLimits(request);
        var samples = new SampleTable();
        var first = default(DateTime);
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        stop.CancelAfter(duration);
        try
        {
            await foreach (var sample in plc.PollValuesAsync(variables, cycle, false, stop.Token).ConfigureAwait(false))
            {
                if (sample.Number == 1)
                {
                    ThrowWhenNothingWasFound(sample.Values);
                    first = sample.TimestampUtc;
                }
                else if (sample.Number == 2 && sample.TimestampUtc - first < cycle / 2)
                {
                    // The interval starts before the names are looked up, so the second reading can follow the first at once.
                    continue;
                }

                samples.Add(sample.TimestampUtc, sample.Values.Select(v => new SampleTable.Cell(v.Name, v.DataType, v.Succeeded ? v.Text : null, v.Error)).ToList());
                if (samples.Count >= max)
                {
                    break;
                }
            }
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            // durationSeconds is over.
        }

        cancellationToken.ThrowIfCancellationRequested();
        return samples.ToJson(duration, cycle, max);
    }

    /// <summary>
    /// The readings of watch with mode samples: the variables once, then one row of values per reading. A structure can
    /// give several values; the columns are those of the first reading, a value that is missing later is null.
    /// </summary>
    internal sealed class SampleTable
    {
        internal sealed record Cell(string Name, string? DataType, string? Value, string? Error);

        private readonly JsonArray _rows = new JsonArray();
        private readonly List<Cell> _columns = new List<Cell>();
        private readonly Dictionary<string, string> _errors = new Dictionary<string, string>(StringComparer.Ordinal);
        private DateTime _first;

        public int Count => _rows.Count;

        public void Add(DateTime timestampUtc, IReadOnlyList<Cell> cells)
        {
            if (_rows.Count == 0)
            {
                _first = timestampUtc;
                _columns.AddRange(cells.DistinctBy(c => c.Name));
            }

            var byName = new Dictionary<string, Cell>(StringComparer.Ordinal);
            foreach (var cell in cells)
            {
                byName[cell.Name] = cell;
                if (cell.Error != null)
                {
                    _errors.TryAdd(cell.Name, cell.Error);
                }
            }

            _rows.Add(new JsonObject
            {
                ["atMs"] = (long)(timestampUtc - _first).TotalMilliseconds,
                ["timestampUtc"] = timestampUtc.ToString("O", CultureInfo.InvariantCulture),
                ["values"] = new JsonArray(_columns.Select(c => (JsonNode?)(byName.TryGetValue(c.Name, out var cell) ? cell.Value : null)).ToArray())
            });
        }

        public JsonObject ToJson(TimeSpan duration, TimeSpan cycle, int max)
        {
            var result = new JsonObject
            {
                ["mode"] = "samples",
                ["cycleMs"] = (long)cycle.TotalMilliseconds,
                ["variableCount"] = _columns.Count,
                ["sampleCount"] = _rows.Count,
                ["variables"] = new JsonArray(_columns.Select(c =>
                {
                    var node = new JsonObject { ["name"] = c.Name };
                    if (!string.IsNullOrEmpty(c.DataType))
                    {
                        node["dataType"] = c.DataType;
                    }

                    if (_errors.TryGetValue(c.Name, out var error))
                    {
                        node["error"] = error;
                    }

                    return (JsonNode)node;
                }).ToArray()),
                ["samples"] = _rows
            };
            if (_rows.Count >= max && max * cycle.TotalMilliseconds < duration.TotalMilliseconds)
            {
                result["truncated"] = true;
                result["note"] = "maxChanges readings were reached before durationSeconds passed.";
            }

            return result;
        }
    }

    private static JsonObject DescribeChange(OnlineValueChange change, bool withTime)
    {
        var node = new JsonObject { ["name"] = change.Name, ["value"] = change.Value };
        if (change.Error != null)
        {
            node["error"] = change.Error;
        }

        if (withTime && change.TimestampUtc.HasValue)
        {
            node["timestampUtc"] = change.TimestampUtc.Value.ToString("O", CultureInfo.InvariantCulture);
        }

        return node;
    }

    private static async Task<JsonObject> WriteValuesAsync(S7CommPlusConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var values = Values(request.Text("values"));
        IReadOnlyList<OnlineWriteResult> written;
        try
        {
            await QuoteCharactersAsync(plc, values, cancellationToken).ConfigureAwait(false);
            written = await plc.WriteValuesAsync(values.ToDictionary(v => v.Key, v => TimeForWriting(v.Value)), cancellationToken).ConfigureAwait(false);
        }
        catch (PlcConnectionException ex) when (IsUnknownVariable(ex))
        {
            // Names and values are all checked before the first value goes to the CPU.
            throw new ReaderNotFoundException(UnknownVariableText(ex) + " Nothing was written.");
        }
        catch (PlcConnectionException ex) when (ex.Message.Contains("cannot be written", StringComparison.OrdinalIgnoreCase))
        {
            throw new ReaderArgumentException(ex.Message.TrimEnd().TrimEnd('.')
                + ". Write values as in the block editors: TRUE, 42, 1.5, T#2s, 'text'. Nothing was written.");
        }

        Dictionary<string, OnlineValue>? now = null;
        string? readBackError = null;
        try
        {
            // Some cycles pass before the values are read back, so a value the program assigns itself shows.
            await Task.Delay(300, cancellationToken).ConfigureAwait(false);
            now = (await plc.ReadValuesAsync(values.Keys.ToList(), cancellationToken).ConfigureAwait(false))
                .ToDictionary(c => c.Name, c => c, StringComparer.Ordinal);
        }
        catch (PlcConnectionException ex)
        {
            readBackError = ex.Message;
        }

        var items = new JsonArray();
        var failed = 0;
        foreach (var item in written)
        {
            var node = new JsonObject { ["name"] = item.Name, ["requested"] = values[item.Name], ["written"] = item.Succeeded };
            if (!item.Succeeded)
            {
                node["error"] = item.Error;
                failed++;
            }

            if (now != null && now.TryGetValue(item.Name, out var current))
            {
                node["valueNow"] = current.Succeeded ? current.Text : null;
                if (item.Succeeded && current.Succeeded && DiffersAsNumber(values[item.Name], current.Text))
                {
                    node["note"] = "The CPU accepted the value, but holds another one now: the program assigns this variable in every cycle.";
                }
            }

            items.Add(node);
        }

        var result = new JsonObject { ["count"] = items.Count, ["failed"] = failed, ["items"] = items };
        if (readBackError != null)
        {
            result["readBackError"] = readBackError;
        }

        return result;
    }

    /// <summary>
    /// A single character for a Char or WChar variable gets its quotes: without them 5 would be written as the character
    /// code 5 and y be refused. The type is only read when a value is a single character.
    /// </summary>
    private static async Task QuoteCharactersAsync(S7CommPlusConnection plc, Dictionary<string, string> values, CancellationToken cancellationToken)
    {
        var single = values.Where(v => v.Value.Length == 1 && v.Value != "'").Select(v => v.Key).ToList();
        if (single.Count == 0)
        {
            return;
        }

        foreach (var current in await plc.ReadValuesAsync(single, cancellationToken).ConfigureAwait(false))
        {
            if (current.Succeeded && values.TryGetValue(current.Name, out var text))
            {
                values[current.Name] = CharacterForWriting(text, current.DataType);
            }
        }
    }

    internal static string CharacterForWriting(string text, string? dataType)
    {
        return text.Length == 1 && text != "'"
            && (string.Equals(dataType, "Char", StringComparison.OrdinalIgnoreCase) || string.Equals(dataType, "WChar", StringComparison.OrdinalIgnoreCase))
            ? "'" + text + "'"
            : text;
    }

    /// <summary>
    /// A time as OpenPEData parses it: units separated by _ (T#2s500ms is T#2s_500ms) and an LTIME in ns without unit,
    /// because the smallest one is out of range otherwise. Every other text unchanged.
    /// </summary>
    internal static string TimeForWriting(string text)
    {
        var time = System.Text.RegularExpressions.Regex.Match(text.Trim(), "^(T|TIME|LT|LTIME)#(-?)([0-9][0-9A-Z_]*)$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        if (!time.Success)
        {
            return text;
        }

        var isLong = time.Groups[1].Value.StartsWith("L", StringComparison.OrdinalIgnoreCase);
        var nanoseconds = System.Text.RegularExpressions.Regex.Match(time.Groups[3].Value, "^([0-9]+)NS$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return isLong && nanoseconds.Success
            ? time.Groups[2].Value + nanoseconds.Groups[1].Value
            : time.Groups[1].Value + "#" + time.Groups[2].Value
                + System.Text.RegularExpressions.Regex.Replace(time.Groups[3].Value, "(?<=[A-Za-z])(?=[0-9])", "_");
    }

    /// <summary>True when both texts are plain numbers with different values (other notations are not compared).</summary>
    internal static bool DiffersAsNumber(string? requested, string? now)
    {
        return double.TryParse(requested, NumberStyles.Float, CultureInfo.InvariantCulture, out var a)
            && double.TryParse(now, NumberStyles.Float, CultureInfo.InvariantCulture, out var b)
            && Math.Abs(a - b) > 1e-6 * Math.Max(1, Math.Abs(a));
    }

    private static PlcOperatingState RequestedState(ReaderRequest request)
    {
        var text = request.Text("state") ?? throw new ReaderArgumentException("state is required: run or stop.");
        if (string.Equals(text, "run", StringComparison.OrdinalIgnoreCase))
        {
            return PlcOperatingState.Run;
        }

        if (string.Equals(text, "stop", StringComparison.OrdinalIgnoreCase))
        {
            return PlcOperatingState.Stop;
        }

        throw new ReaderArgumentException("state must be run or stop, not '" + text + "'. Nothing was changed.");
    }

    private static async Task<JsonObject> SetOperatingStateAsync(S7CommPlusConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var state = RequestedState(request);
        var before = await plc.GetStatusAsync(cancellationToken).ConfigureAwait(false);
        await plc.SetOperatingStateAsync(state, cancellationToken).ConfigureAwait(false);

        // The CPU needs a moment for the change (startup OBs); the state is read until it is the requested one.
        var after = before;
        var wanted = state == PlcOperatingState.Run ? "RUN" : "STOP";
        for (var i = 0; i < 20; i++)
        {
            await Task.Delay(250, cancellationToken).ConfigureAwait(false);
            after = await plc.GetStatusAsync(cancellationToken).ConfigureAwait(false);
            if (after.OperatingState.StartsWith(wanted, StringComparison.OrdinalIgnoreCase))
            {
                break;
            }
        }

        return new JsonObject
        {
            ["requested"] = wanted,
            ["operatingStateBefore"] = before.OperatingState,
            ["operatingState"] = after.OperatingState,
            ["reached"] = after.OperatingState.StartsWith(wanted, StringComparison.OrdinalIgnoreCase)
        };
    }

    /// <summary>
    /// The diagnostics buffer with the newest entry first. An S7-1500 answers in that order, an S7-1200 the other way round;
    /// the order of the CPU is kept (or reversed) as a whole, because entries of one moment and a changed clock do not sort by time.
    /// </summary>
    internal static List<T> NewestFirst<T>(IEnumerable<T> entries, Func<T, DateTime> time)
    {
        var list = entries.ToList();
        var rising = 0;
        for (var i = 1; i < list.Count; i++)
        {
            rising += time(list[i]).CompareTo(time(list[i - 1]));
        }

        if (rising > 0)
        {
            list.Reverse();
        }

        return list;
    }

    /// <summary>
    /// Event 16#400E names the requested change; the text always says WARM RESTART, also when the CPU goes to STOP.
    /// The details tell the change, so a request to STOP gets its own word.
    /// </summary>
    internal static string StateChangeText(string text, IReadOnlyList<string> details)
    {
        const string Restart = "initiated request: WARM RESTART";
        return text != null && text.Contains(Restart, StringComparison.Ordinal)
            && details.Any(d => d.Contains("from RUN to STOP", StringComparison.OrdinalIgnoreCase))
            ? text.Replace(Restart, "initiated request: STOP", StringComparison.Ordinal)
            : text!;
    }

    private static async Task<JsonObject> DiagnosticsAsync(S7CommPlusConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var entries = NewestFirst(await plc.GetDiagnosticsAsync(cancellationToken).ConfigureAwait(false), e => e.TimestampUtc);
        return Page(entries.Select((entry, i) => (Entry: entry, Index: i + 1)).ToList(), request, 50, row =>
        {
            var e = row.Entry;
            var node = new JsonObject
            {
                ["index"] = row.Index,
                ["timestampUtc"] = e.TimestampUtc.ToString("O", CultureInfo.InvariantCulture),
                ["eventId"] = "16#" + e.EventId.ToString("X4", CultureInfo.InvariantCulture),
                ["direction"] = e.IsIncoming ? "incoming" : "outgoing",
                ["category"] = e.Category,
                ["text"] = StateChangeText(e.Text, e.Details)
            };
            if (e.Details.Count > 0)
            {
                node["details"] = new JsonArray(e.Details.Select(d => (JsonNode)d).ToArray());
            }

            return node;
        });
    }

    private static async Task<JsonObject> AlarmsAsync(S7CommPlusConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var language = request.Text("language") ?? "en";
        var german = language.StartsWith("de", StringComparison.OrdinalIgnoreCase);
        if (!german && !language.StartsWith("en", StringComparison.OrdinalIgnoreCase))
        {
            throw new ReaderArgumentException("language must be en or de, not '" + language + "'.");
        }

        var alarms = await plc.ReadAlarmsAsync(german, cancellationToken).ConfigureAwait(false);
        var page = Page(alarms.ToList(), request, 200, a =>
        {
            var node = new JsonObject
            {
                ["alarmId"] = a.AlarmId.ToString(CultureInfo.InvariantCulture),
                ["comingUtc"] = a.ComingUtc?.ToString("O", CultureInfo.InvariantCulture),
                ["text"] = a.Text,
                ["source"] = a.Source
            };
            if (!string.IsNullOrEmpty(a.Info))
            {
                node["info"] = a.Info;
            }

            if (a.EventId.HasValue)
            {
                node["eventId"] = a.EventId.Value;
            }

            if (a.Priority.HasValue)
            {
                node["priority"] = a.Priority.Value;
            }

            return node;
        });
        page["language"] = german ? "de" : "en";
        return page;
    }

    private static async Task<JsonObject> HardwareAsync(S7CommPlusConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var root = await plc.ReadHardwareAsync(cancellationToken).ConfigureAwait(false);
        var onlyFaults = request.Flag("onlyFaults");
        var modules = 0;
        var faults = new JsonArray();
        Count(root, string.Empty, ref modules, faults);
        var result = new JsonObject { ["moduleCount"] = modules, ["faultCount"] = faults.Count, ["faults"] = faults };
        if (!onlyFaults)
        {
            result["hardware"] = DescribeModule(root);
        }

        return result;
    }

    private static void Count(OnlineModule module, string path, ref int modules, JsonArray faults)
    {
        modules++;
        var here = path.Length == 0 ? module.Name : path + " / " + module.Name;
        if (module.HasFault)
        {
            faults.Add(new JsonObject { ["path"] = here, ["state"] = module.State, ["hardwareId"] = module.HardwareId });
        }

        foreach (var child in module.Children)
        {
            Count(child, here, ref modules, faults);
        }
    }

    private static JsonObject DescribeModule(OnlineModule module)
    {
        var node = new JsonObject { ["name"] = module.Name };
        if (module.HardwareId.HasValue)
        {
            node["hardwareId"] = module.HardwareId.Value;
        }

        if (module.HasFault)
        {
            node["hasFault"] = true;
        }

        if (!string.IsNullOrEmpty(module.State))
        {
            node["state"] = module.State;
        }

        if (Printable(module.OrderNumber) is { } orderNumber)
        {
            node["orderNumber"] = orderNumber;
        }

        if (Printable(module.SerialNumber) is { } serialNumber)
        {
            node["serialNumber"] = serialNumber;
        }

        if (Printable(module.Firmware) is { } firmware)
        {
            node["firmware"] = firmware;
        }

        if (module.Children.Count > 0)
        {
            node["children"] = new JsonArray(module.Children.Select(c => (JsonNode)DescribeModule(c)).ToArray());
        }

        return node;
    }

    private static async Task<JsonObject> ProfinetAsync(S7CommPlusConnection plc, CancellationToken cancellationToken)
    {
        var pn = await plc.ReadProfinetInterfaceAsync(cancellationToken).ConfigureAwait(false);
        if (pn == null)
        {
            return new JsonObject { ["available"] = false, ["note"] = "The CPU does not report its PROFINET interface." };
        }

        return new JsonObject
        {
            ["available"] = true,
            ["stationName"] = pn.StationName,
            ["macAddress"] = pn.MacAddress,
            ["ipAddress"] = pn.IpAddress,
            ["subnetMask"] = pn.SubnetMask,
            ["router"] = pn.Router,
            ["ports"] = new JsonArray(pn.Ports.Select(p => (JsonNode)new JsonObject
            {
                ["name"] = p.Name,
                ["linkUp"] = p.LinkUp,
                ["medium"] = p.Medium,
                ["neighbours"] = new JsonArray(p.Neighbours.Select(n => (JsonNode)n).ToArray())
            }).ToArray())
        };
    }

    private static async Task<JsonObject> UploadAsync(S7CommPlusConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var targetPath = request.Text("targetPath") ?? throw new ReaderArgumentException("upload needs targetPath, the folder for the program files.");
        var folder = Path.GetFullPath(targetPath);
        var upload = await plc.UploadProgramAsync(folder, request.Flag("keepXml"), null, cancellationToken).ConfigureAwait(false);
        var result = new JsonObject
        {
            ["targetPath"] = upload.Folder,
            ["index"] = Path.Combine(upload.Folder, "README.md"),
            ["blocks"] = upload.Blocks,
            ["failed"] = upload.Failed,
            ["folders"] = new JsonArray(Directory.Exists(upload.Folder)
                ? Directory.GetDirectories(upload.Folder).Select(d => (JsonNode)Path.GetFileName(d)).ToArray()
                : Array.Empty<JsonNode>())
        };
        if (upload.Problems.Count > 0)
        {
            result["problems"] = new JsonArray(upload.Problems.Select(p => (JsonNode)p).ToArray());
        }

        return result;
    }

    private static async Task<JsonObject> MonitorCheckAsync(S7CommPlusConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var safety = await plc.ReadMonitorSafetyAsync(cancellationToken).ConfigureAwait(false);
        var result = new JsonObject
        {
            ["monitoringAllowed"] = safety.MonitoringAllowed,
            ["refusal"] = safety.Refusal,
            ["simulation"] = safety.Simulation,
            ["rules"] = new JsonArray(safety.Rules.Select(r => (JsonNode)new JsonObject
            {
                ["name"] = r.Name,
                ["state"] = r.State,
                ["restricts"] = r.Restricts
            }).ToArray())
        };
        if (request.Text("block") == null)
        {
            return result;
        }

        var blocks = await ResolveBlocksAsync(plc, request, CodeBlockTypes, MaxBlocksPerCall, cancellationToken).ConfigureAwait(false);
        var items = new JsonArray();
        foreach (var block in blocks)
        {
            var assessment = await plc.AssessBlockMonitoringAsync(block.Type, block.Number, cancellationToken).ConfigureAwait(false);
            items.Add(DescribeAssessment(assessment, block));
        }

        result["count"] = items.Count;
        result["items"] = items;
        return result;
    }

    private static JsonObject DescribeAssessment(BlockMonitorAssessment assessment, OnlineBlock block)
    {
        var node = DescribeBlock(block);
        node["canMonitor"] = assessment.CanMonitor;
        node["verdict"] = assessment.Verdict.ToString();
        node["reason"] = assessment.Reason;
        node["networkCount"] = assessment.Networks;
        node["hasDebugInfo"] = assessment.HasDebugInfo;
        node["knowHowProtected"] = assessment.KnowHowProtected;
        return node;
    }

    private static async Task<JsonObject> CallPathsAsync(S7CommPlusConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var block = (await ResolveBlocksAsync(plc, request, new[] { "FB", "FC" }, 1, cancellationToken).ConfigureAwait(false))[0];
        var environments = await plc.ReadCallEnvironmentsAsync(block.Type, block.Number, cancellationToken).ConfigureAwait(false);
        var result = DescribeBlock(block);
        result["count"] = environments.Count;
        result["items"] = new JsonArray(environments.Select(e =>
        {
            var node = new JsonObject { ["label"] = e.Label, ["callInstance"] = e.Path };
            if (e.InstancePath != null)
            {
                node["instancePath"] = e.InstancePath;
            }

            return (JsonNode)node;
        }).ToArray());
        return result;
    }

    private static async Task<JsonObject> MonitorAsync(S7CommPlusConnection plc, ReaderRequest request, CancellationToken cancellationToken)
    {
        var block = (await ResolveBlocksAsync(plc, request, CodeBlockTypes, 1, cancellationToken).ConfigureAwait(false))[0];
        var wanted = (int)request.Number("samples", 1, 1, 50);
        var structured = Detail(request, "text", "text", "structured") == "structured";
        var notes = new List<string>();
        var options = new BlockMonitorOptions
        {
            Instance = request.Text("callInstance"),
            SampleTimeout = TimeSpan.FromSeconds(request.Number("sampleTimeoutSeconds", 5, 1, 120)),
            Progress = new NoteCollector(notes)
        };
        var samples = new JsonArray();
        var emptySamples = 0;
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        try
        {
            await foreach (var sample in plc.MonitorBlockAsync(block.Type, block.Number, options, stop.Token).ConfigureAwait(false))
            {
                if (wanted > 1 && emptySamples < wanted * 5 && sample.Networks.Count > 0 && sample.Networks.All(n => n.Executed == false))
                {
                    // A sample exists only because the block ran; one without any executed network was taken outside the run
                    // (seen at an S7-1511 V2.5 from the second sample on) and tells nothing.
                    emptySamples++;
                    continue;
                }

                var node = new JsonObject
                {
                    ["number"] = samples.Count + 1,
                    ["time"] = sample.Timestamp.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture),
                    ["text"] = sample.Text
                };
                if (structured)
                {
                    AddStructure(node, sample);
                }

                samples.Add(node);
                if (samples.Count >= wanted)
                {
                    stop.Cancel();
                }
            }
        }
        catch (Exception ex) when (samples.Count == 0 && IsNothingToMonitor(ex))
        {
            // The CPU answered; the library found no code to follow (seen with a block without networks). Not a connection fault.
            var empty = DescribeBlock(block);
            empty["sampleCount"] = 0;
            empty["samples"] = samples;
            empty["ended"] = "The block has nothing to monitor: no program code was found in it (typical for a block without networks). "
                + "TiaPlcOnline(blockSource) shows its code.";
            return empty;
        }

        cancellationToken.ThrowIfCancellationRequested();
        var result = DescribeBlock(block);
        if (options.Instance != null)
        {
            result["callInstance"] = options.Instance;
        }

        result["sampleCount"] = samples.Count;
        result["samples"] = samples;
        if (emptySamples > 0)
        {
            result["emptySamplesSkipped"] = emptySamples;
        }

        if (samples.Count < wanted)
        {
            result["ended"] = samples.Count == 0
                ? "The block was not executed within sampleTimeoutSeconds (" + (int)options.SampleTimeout.TotalSeconds + " s): it is not called, "
                    + "the call is not reached, or the CPU is not in RUN."
                : "The block was not executed again within sampleTimeoutSeconds.";
        }

        if (notes.Count > 0)
        {
            result["notes"] = new JsonArray(notes.Distinct().Select(n => (JsonNode)n).ToArray());
        }

        return result;
    }

    /// <summary>The monitor failed inside the library on the block itself (an index outside its code), not on the connection.</summary>
    internal static bool IsNothingToMonitor(Exception ex)
    {
        for (var current = ex; current != null; current = current.InnerException)
        {
            if (current is ArgumentOutOfRangeException or IndexOutOfRangeException
                || current.Message.Contains("Index was out of range", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static void AddStructure(JsonObject node, BlockMonitorSample sample)
    {
        if (sample.Networks.Count > 0)
        {
            node["networks"] = new JsonArray(sample.Networks.Select(n =>
            {
                var network = new JsonObject { ["number"] = n.Number, ["language"] = n.Language, ["executed"] = n.Executed };
                if (n.Elements.Count > 0)
                {
                    network["elements"] = new JsonArray(n.Elements.Select(e => (JsonNode)DescribeElement(e)).ToArray());
                }

                if (n.Statements.Count > 0)
                {
                    network["statements"] = new JsonArray(n.Statements.Select(s =>
                    {
                        var statement = new JsonObject { ["text"] = s.Text, ["depth"] = s.Depth, ["executed"] = s.Executed };
                        if (s.Result.HasValue)
                        {
                            statement["result"] = s.Result.Value;
                        }

                        if (s.Reads.Count > 0)
                        {
                            statement["reads"] = new JsonObject(Distinct(s.Reads.Select(r => new KeyValuePair<string, JsonNode?>(r.Name, r.Value))));
                        }

                        if (s.Target != null)
                        {
                            statement["target"] = new JsonObject { ["name"] = s.Target.Name, ["value"] = s.Target.Value };
                        }

                        return (JsonNode)statement;
                    }).ToArray());
                }

                return (JsonNode)network;
            }).ToArray());
        }

        if (sample.Steps.Count > 0)
        {
            node["steps"] = new JsonArray(sample.Steps.Select(s => (JsonNode)new JsonObject
            {
                ["number"] = s.Number,
                ["name"] = s.Name,
                ["initial"] = s.Initial,
                ["active"] = s.Active,
                ["timeMs"] = s.TimeMs,
                ["uninterruptedMs"] = s.UninterruptedMs,
                ["actions"] = new JsonArray(s.Actions.Select(a => (JsonNode)new JsonObject
                {
                    ["qualifier"] = a.Qualifier,
                    ["operand"] = a.Operand,
                    ["value"] = a.Value,
                    ["time"] = a.Time
                }).ToArray()),
                ["interlock"] = new JsonArray(s.Interlock.Select(e => (JsonNode)DescribeElement(e)).ToArray()),
                ["supervision"] = new JsonArray(s.Supervision.Select(e => (JsonNode)DescribeElement(e)).ToArray()),
                ["successors"] = s.Successors
            }).ToArray());
        }

        if (sample.Transitions.Count > 0)
        {
            node["transitions"] = new JsonArray(sample.Transitions.Select(t => (JsonNode)new JsonObject
            {
                ["number"] = t.Number,
                ["name"] = t.Name,
                ["valid"] = t.Valid,
                ["fulfilled"] = t.Fulfilled,
                ["condition"] = new JsonArray(t.Condition.Select(e => (JsonNode)DescribeElement(e)).ToArray()),
                ["target"] = t.Target
            }).ToArray());
        }
    }

    /// <summary>
    /// Identification text as a module reports it, without the control characters that pad an empty or short field;
    /// null when nothing readable is left.
    /// </summary>
    internal static string? Printable(string? text)
    {
        if (text == null)
        {
            return null;
        }

        var clean = new string(text.Where(c => !char.IsControl(c)).ToArray()).Trim();
        return clean.Length == 0 ? null : clean;
    }

    private static JsonObject DescribeElement(NetworkElementStatus element)
    {
        var node = new JsonObject
        {
            ["id"] = element.Id,
            ["kind"] = element.Kind,
            ["text"] = element.Text,
            ["powerIn"] = element.PowerIn,
            ["powerOut"] = element.PowerOut
        };
        if (element.Pins.Count > 0)
        {
            node["pins"] = new JsonArray(element.Pins.Select(p => (JsonNode)new JsonObject
            {
                ["pin"] = p.Pin,
                ["name"] = p.Name,
                ["value"] = p.Value
            }).ToArray());
        }

        return node;
    }

    /// <summary>A JSON object takes a name once; the first value of a repeated name stays.</summary>
    private static IEnumerable<KeyValuePair<string, JsonNode?>> Distinct(IEnumerable<KeyValuePair<string, JsonNode?>> pairs)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var pair in pairs)
        {
            if (seen.Add(pair.Key))
            {
                yield return pair;
            }
        }
    }

    /// <summary>blockFiles: code blocks from a folder with their XML parts (an upload with keepXml), without a CPU.</summary>
    private static JsonObject BlockFilesOf(ReaderRequest request)
    {
        var folder = request.Text("folder") ?? throw new ReaderArgumentException("folder is required: a folder with block folders, as upload with keepXml true writes them.");
        if (!Directory.Exists(folder))
        {
            throw new ReaderNotFoundException("The folder '" + folder + "' does not exist.");
        }

        var full = Detail(request, "summary") == "full";
        var files = BlockFiles.Read(folder);
        var names = request.Text("block") is { } blockText ? BlockSelector.Parse(blockText) : null;
        var selected = files.Where(f => names == null || names.Matches(f.Networks.Block)).ToList();
        if (names != null && selected.Count == 0)
        {
            throw new ReaderNotFoundException("No block '" + request.Text("block") + "' in '" + folder + "'. Blocks: "
                + Preview(files.Select(f => f.Networks.Block.Type + f.Networks.Block.Number + " " + f.Networks.Block.Name)) + ".");
        }

        var result = Page(selected, request, full ? 5 : 200, f =>
        {
            var node = DescribeNetworks(f.Networks, full);
            node["folder"] = f.Folder;
            node["assessment"] = DescribeAssessment(f.Assessment, f.Networks.Block);
            return node;
        });
        result["folder"] = Path.GetFullPath(folder);
        if (files.Count == 0)
        {
            result["note"] = "The folder holds no block folder with XML parts (2533_*.xml). TiaPlcOnline(upload) with keepXml true writes them.";
        }

        return result;
    }

    /// <summary>
    /// The blocks that the argument block names: a reference (FB12, DB 5), a block name, a JSON array or comma-separated
    /// list of those, or a wildcard on the names. A name that is not in the CPU is an error that names similar blocks.
    /// </summary>
    private static async Task<List<OnlineBlock>> ResolveBlocksAsync(
        S7CommPlusConnection plc,
        ReaderRequest request,
        string[] allowedTypes,
        int max,
        CancellationToken cancellationToken)
    {
        var text = request.Text("block") ?? throw new ReaderArgumentException(
            "block is required: a block as type and number (e.g. " + allowedTypes[0] + "1) or its name; blocks lists them.");
        var all = await plc.GetBlocksAsync(false, cancellationToken).ConfigureAwait(false);
        var selector = BlockSelector.Parse(text);
        var matches = all.Where(selector.Matches).ToList();
        var missing = selector.Missing(all).ToList();
        if (missing.Count > 0 || matches.Count == 0)
        {
            var what = missing.Count > 0 ? string.Join(", ", missing) : text;
            var wanted = missing.Count > 0 ? missing : new List<string> { text };
            var similar = SimilarBlocks(all, wanted, allowedTypes).Select(Label).ToList();
            var offered = all.Where(b => Array.IndexOf(allowedTypes, b.Type) >= 0).Select(Label);
            throw new ReaderNotFoundException("No block '" + what + "' in the CPU. "
                + (similar.Count > 0 ? "Did you mean: " + Preview(similar) : string.Join(", ", allowedTypes) + " blocks: " + Preview(offered)) + ".");
        }

        var wrong = matches.Where(b => Array.IndexOf(allowedTypes, b.Type) < 0).ToList();
        if (wrong.Count > 0 && wrong.Count < matches.Count && (text.Contains('*') || text.Contains('?')))
        {
            // A wildcard such as FB* also matches the names of instance DBs; it means the blocks this operation takes.
            matches = matches.Except(wrong).ToList();
            wrong.Clear();
        }

        if (wrong.Count > 0)
        {
            throw new ReaderArgumentException(wrong[0].Type + wrong[0].Number + " (" + wrong[0].Name + ") is no " + string.Join(", ", allowedTypes)
                + ": this operation takes " + string.Join(", ", allowedTypes) + " blocks.");
        }

        if (matches.Count > max)
        {
            throw new ReaderArgumentException(max == 1
                ? "block names " + matches.Count + " blocks (" + Preview(matches.Select(b => b.Type + b.Number + " " + b.Name)) + "); this operation takes one."
                : "block names " + matches.Count + " blocks; this operation takes at most " + max + " per call. Narrow block.");
        }

        return matches;
    }

    private static string Label(OnlineBlock block)
    {
        return block.Type + block.Number + " " + block.Name;
    }

    /// <summary>
    /// The blocks whose name or reference is closest to what was asked for: a name inside the other one, or a few
    /// letters apart (a typing error). Blocks the operation takes come first, closest first, at most eight.
    /// </summary>
    internal static List<OnlineBlock> SimilarBlocks(IReadOnlyList<OnlineBlock> all, IReadOnlyList<string> wanted, string[] allowedTypes)
    {
        var ranked = new List<(OnlineBlock Block, int Distance)>();
        foreach (var block in all)
        {
            var best = int.MaxValue;
            foreach (var entry in wanted)
            {
                var name = entry.Trim().Trim('"');
                if (name.Length == 0 || name.Contains('*') || name.Contains('?'))
                {
                    continue;
                }

                var reference = block.Type + block.Number;
                int distance;
                if (block.Name.Contains(name, StringComparison.OrdinalIgnoreCase) || name.Contains(block.Name, StringComparison.OrdinalIgnoreCase))
                {
                    distance = 1;
                }
                else
                {
                    distance = Math.Min(EditDistance(name, block.Name), EditDistance(name, reference));
                    if (distance > (name.Length <= 4 ? 1 : Math.Max(2, name.Length / 3)))
                    {
                        continue;
                    }
                }

                best = Math.Min(best, distance);
            }

            if (best != int.MaxValue)
            {
                ranked.Add((block, best));
            }
        }

        return ranked
            .OrderBy(r => Array.IndexOf(allowedTypes, r.Block.Type) < 0)
            .ThenBy(r => r.Distance)
            .ThenBy(r => r.Block.Name, StringComparer.OrdinalIgnoreCase)
            .Take(8)
            .Select(r => r.Block)
            .ToList();
    }

    /// <summary>Number of letters to insert, remove or replace to get from one text to the other, case ignored.</summary>
    internal static int EditDistance(string a, string b)
    {
        a = a.ToUpperInvariant();
        b = b.ToUpperInvariant();
        var previous = new int[b.Length + 1];
        var current = new int[b.Length + 1];
        for (var j = 0; j <= b.Length; j++)
        {
            previous[j] = j;
        }

        for (var i = 1; i <= a.Length; i++)
        {
            current[0] = i;
            for (var j = 1; j <= b.Length; j++)
            {
                var cost = a[i - 1] == b[j - 1] ? 0 : 1;
                current[j] = Math.Min(Math.Min(current[j - 1] + 1, previous[j] + 1), previous[j - 1] + cost);
            }

            (previous, current) = (current, previous);
        }

        return previous[b.Length];
    }

    private static string Preview(IEnumerable<string> names)
    {
        var list = names.ToList();
        return list.Count == 0 ? "none" : string.Join(", ", list.Take(20)) + (list.Count > 20 ? ", ... (" + list.Count + ")" : string.Empty);
    }

    /// <summary>variables: one name, a JSON array of names, or names separated by commas or semicolons (not inside brackets).</summary>
    internal static List<string> Variables(string? text)
    {
        if (text == null)
        {
            throw new ReaderArgumentException("variables is required: PLC tags (name or address such as %M10.0) or data block variables "
                + "(\"DbName\".Member), as a JSON array of strings.");
        }

        var list = SplitNames(text, "variables");
        if (list.Count == 0)
        {
            throw new ReaderArgumentException("variables names no variable.");
        }

        if (list.Count > MaxVariablesPerCall)
        {
            throw new ReaderArgumentException("variables names " + list.Count + " variables; one call takes at most " + MaxVariablesPerCall + ".");
        }

        return list;
    }

    internal static List<string> SplitNames(string text, string argument)
    {
        var trimmed = text.Trim();
        if (trimmed.StartsWith('['))
        {
            try
            {
                if (JsonNode.Parse(trimmed) is JsonArray array)
                {
                    return array.Select(n => n?.ToString().Trim() ?? string.Empty).Where(n => n.Length > 0).ToList();
                }
            }
            catch (JsonException ex)
            {
                throw new ReaderArgumentException(argument + " is no JSON array of strings: " + ex.Message);
            }
        }

        var list = new List<string>();
        var depth = 0;
        var quoted = false;
        var start = 0;
        for (var i = 0; i <= trimmed.Length; i++)
        {
            var c = i < trimmed.Length ? trimmed[i] : ',';
            if (c == '"')
            {
                quoted = !quoted;
            }
            else if (!quoted && c == '[')
            {
                depth++;
            }
            else if (!quoted && c == ']')
            {
                depth--;
            }
            else if ((c == ',' || c == ';') && !quoted && depth <= 0)
            {
                var part = trimmed.Substring(start, i - start).Trim();
                if (part.Length > 0)
                {
                    list.Add(part);
                }

                start = i + 1;
            }
        }

        return list;
    }

    /// <summary>values: a JSON object of variable name and value as text, e.g. {"Motor_On":"TRUE","\"Data\".Speed":"42"}.</summary>
    internal static Dictionary<string, string> Values(string? text)
    {
        const string Example = "{\"Motor_On\":\"TRUE\",\"\\\"Data\\\".Speed\":\"42\"}";
        if (text == null)
        {
            throw new ReaderArgumentException("values is required: a JSON object of variable and value, e.g. " + Example + ".");
        }

        JsonObject? given;
        try
        {
            given = JsonNode.Parse(text) as JsonObject;
        }
        catch (JsonException ex)
        {
            throw new ReaderArgumentException("values is no JSON object (" + ex.Message + "): expected e.g. " + Example + ".");
        }

        if (given == null || given.Count == 0)
        {
            throw new ReaderArgumentException("values must be a JSON object with at least one variable, e.g. " + Example + ".");
        }

        if (given.Count > MaxVariablesPerCall)
        {
            throw new ReaderArgumentException("values names " + given.Count + " variables; one call takes at most " + MaxVariablesPerCall + ".");
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var pair in given)
        {
            if (pair.Value is JsonObject || pair.Value is JsonArray || pair.Value == null)
            {
                throw new ReaderArgumentException("values." + pair.Key + " must be a single value (text, number or true/false); only elementary variables can be written.");
            }

            values[pair.Key.Trim()] = pair.Value.GetValueKind() switch
            {
                JsonValueKind.True => "TRUE",
                JsonValueKind.False => "FALSE",
                JsonValueKind.String => pair.Value.GetValue<string>(),
                _ => pair.Value.ToJsonString()
            };
        }

        return values;
    }

    private static string Detail(ReaderRequest request, string defaultValue, string first = "summary", string second = "full")
    {
        var detail = request.Text("detail") ?? defaultValue;
        if (detail != first && detail != second)
        {
            throw new ReaderArgumentException("detail must be " + first + " or " + second + ", not '" + detail + "'.");
        }

        return detail;
    }

    internal static JsonObject Page<T>(List<T> entries, ReaderRequest request, int defaultMax, Func<T, JsonNode> render)
    {
        var maxItems = (int)request.Number("maxItems", defaultMax, 1, 100000);
        var offset = ReaderObjects.Cursor(request.Text("cursor"), entries.Count);
        var page = entries.Skip(offset).Take(maxItems).ToList();
        var result = new JsonObject
        {
            ["count"] = entries.Count,
            ["offset"] = offset,
            ["returned"] = page.Count,
            ["items"] = new JsonArray(page.Select(render).ToArray())
        };
        if (offset + page.Count < entries.Count)
        {
            result["nextCursor"] = (offset + page.Count).ToString(CultureInfo.InvariantCulture);
        }

        return result;
    }

    private sealed class NoteCollector : IProgress<string>
    {
        private readonly List<string> _notes;

        public NoteCollector(List<string> notes)
        {
            _notes = notes;
        }

        public void Report(string value)
        {
            lock (_notes)
            {
                if (_notes.Count < 50)
                {
                    _notes.Add(value);
                }
            }
        }
    }

    /// <summary>Selects blocks by reference (FB12), by name or by a wildcard on the name.</summary>
    internal sealed class BlockSelector
    {
        private readonly List<(string Text, string? Type, int Number, NameSelector? Name)> _entries = new List<(string, string?, int, NameSelector?)>();

        public static BlockSelector Parse(string text)
        {
            var selector = new BlockSelector();
            foreach (var part in SplitNames(text, "block"))
            {
                var name = part.Trim('"');
                var reference = BlockReference.Match(name);
                if (reference.Success)
                {
                    selector._entries.Add((part, reference.Groups[1].Value.ToUpperInvariant(), int.Parse(reference.Groups[2].Value, CultureInfo.InvariantCulture), null));
                }
                else
                {
                    selector._entries.Add((part, null, 0, NameSelector.Parse(name)));
                }
            }

            if (selector._entries.Count == 0)
            {
                throw new ReaderArgumentException("block names no block.");
            }

            return selector;
        }

        public bool Matches(OnlineBlock block)
        {
            return _entries.Any(e => Matches(e, block));
        }

        /// <summary>The entries without a wildcard that match no block.</summary>
        public IEnumerable<string> Missing(IReadOnlyList<OnlineBlock> blocks)
        {
            return _entries
                .Where(e => e.Name == null || !e.Name.HasWildcard)
                .Where(e => !blocks.Any(b => Matches(e, b)))
                .Select(e => e.Text.Trim('"'));
        }

        private static bool Matches((string Text, string? Type, int Number, NameSelector? Name) entry, OnlineBlock block)
        {
            return entry.Type != null
                ? block.Type == entry.Type && block.Number == entry.Number
                : entry.Name!.Matches(block.Name);
        }
    }
}
