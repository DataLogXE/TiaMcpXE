// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Globalization;
using System.Text.Json.Nodes;
using OpenPEData.Blocks.Mc7;
using OpenPEData.Projects.Step7;

namespace TiaMcpXE.OfflineReader;

/// <summary>
/// The operations of TiaStep7Project: STEP 7 V5 projects and libraries (.s7p, .s7l, the project folder or a .zip archive)
/// read with OpenPEData, without STEP 7 and without TIA Portal. The files are only read.
/// </summary>
internal static class ReaderStep7
{
    /// <summary>Prefix of the operations in a request (step7.overview, step7.blocks ...).</summary>
    public const string Prefix = "step7.";

    private const int MaxBlocksPerCall = 20;

    internal static readonly string[] Operations =
    {
        "overview", "blocks", "blockSource", "dbValues", "symbols", "sources", "hardware", "networks"
    };

    public static bool Handles(string operation)
    {
        return operation.StartsWith(Prefix, StringComparison.Ordinal);
    }

    public static void Run(ReaderRequest request, JsonObject response, CancellationToken cancellationToken)
    {
        var operation = request.Operation.Substring(Prefix.Length);
        if (Array.IndexOf(Operations, operation) < 0)
        {
            throw new ReaderArgumentException("Unknown operation '" + operation + "'. Operations: " + string.Join(", ", Operations) + ".");
        }

        if (string.IsNullOrWhiteSpace(request.Path))
        {
            throw new ReaderArgumentException("The request has no path.");
        }

        using var project = Step7Project.Open(request.Path, cancellationToken);
        response["file"] = new JsonObject
        {
            ["path"] = project.Path,
            ["kind"] = project.Info.Kind == Step7ProjectKind.Library ? "library" : "project",
            ["name"] = project.Info.Name,
            ["created"] = Time(project.Info.Created),
            ["modified"] = Time(project.Info.Modified)
        };
        response["readState"] = null;
        response["data"] = operation switch
        {
            "overview" => Overview(project, cancellationToken),
            "blocks" => Blocks(project, request, cancellationToken),
            "blockSource" => BlockSource(project, request, cancellationToken),
            "dbValues" => DbValues(project, request, cancellationToken),
            "symbols" => Symbols(project, request, cancellationToken),
            "sources" => Sources(project, request, cancellationToken),
            "hardware" => Hardware(project, request, cancellationToken),
            _ => Networks(project, request, cancellationToken)
        };
    }

    private static string? Time(DateTime? time)
    {
        return time?.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
    }

    /// <summary>Text of the project with one line feed per line, as all other texts of the results.</summary>
    internal static string Lines(string text)
    {
        return text.Replace("\r\n", "\n").Trim('\n');
    }

    /// <summary>mnemonics: international (default: A, I, Q) or german (U, E, A).</summary>
    internal static Mc7Mnemonics Mnemonics(ReaderRequest request)
    {
        var text = request.Text("mnemonics") ?? "international";
        return text.ToLowerInvariant() switch
        {
            "international" => Mc7Mnemonics.International,
            "german" => Mc7Mnemonics.German,
            _ => throw new ReaderArgumentException("mnemonics must be international or german, not '" + text + "'.")
        };
    }

    /// <summary>The S7 programs that the argument program names; all without it.</summary>
    internal static List<Step7Program> Programs(Step7Project project, ReaderRequest request, CancellationToken cancellationToken)
    {
        var all = project.GetContent(cancellationToken).Programs;
        if (request.Text("program") is not { } text)
        {
            return all.ToList();
        }

        var names = NameSelector.Parse(text);
        var selected = all.Where(p => names.Matches(p.Name)).ToList();
        if (selected.Count == 0)
        {
            throw new ReaderNotFoundException("No S7 program '" + text + "' in the project. Programs: " + Preview(all.Select(p => p.Name)) + ".");
        }

        return selected;
    }

    private static string Preview(IEnumerable<string> names)
    {
        var list = names.ToList();
        return list.Count == 0 ? "none" : string.Join(", ", list.Take(20)) + (list.Count > 20 ? ", ... (" + list.Count + ")" : string.Empty);
    }

    private static JsonObject Overview(Step7Project project, CancellationToken cancellationToken)
    {
        var programs = project.GetContent(cancellationToken).Programs;
        var hardware = project.GetHardware(cancellationToken);
        var networks = project.GetNetworks(cancellationToken);
        var issues = project.GetIssues(cancellationToken);
        var result = new JsonObject
        {
            ["programs"] = new JsonArray(programs.Select(p => (JsonNode)new JsonObject
            {
                ["name"] = p.Name,
                ["created"] = Time(p.Created),
                ["modified"] = Time(p.Modified),
                ["blockCount"] = p.Blocks.Count,
                ["byType"] = new JsonObject(p.Blocks.GroupBy(b => b.Type).Select(g => new KeyValuePair<string, JsonNode?>(g.Key, g.Count()))),
                ["sourceCount"] = p.Sources.Count,
                ["symbolCount"] = p.Symbols.Count
            }).ToArray()),
            ["stations"] = new JsonArray(hardware.Stations.Select(s => (JsonNode)new JsonObject
            {
                ["name"] = s.Name,
                ["type"] = s.Type,
                ["cpus"] = new JsonArray(s.AllModules().Where(m => m.Kind == "CPU").Select(m => (JsonNode)new JsonObject
                {
                    ["name"] = m.Name,
                    ["type"] = m.TypeName,
                    ["orderNumber"] = m.OrderNumber,
                    ["firmware"] = m.Firmware,
                    ["program"] = m.Program
                }).ToArray())
            }).ToArray()),
            ["subnets"] = new JsonArray(networks.Subnets.Select(s => (JsonNode)new JsonObject
            {
                ["name"] = s.Name,
                ["kind"] = s.Kind,
                ["nodeCount"] = s.Nodes.Count
            }).ToArray()),
            ["connectionCount"] = networks.Connections.Count,
            ["issueCount"] = issues.Count
        };
        if (issues.Count > 0)
        {
            result["issues"] = new JsonArray(issues.Take(50).Select(i => (JsonNode)new JsonObject { ["key"] = i.Key, ["message"] = i.Message }).ToArray());
        }

        return result;
    }

    /// <summary>A block with the program it belongs to and its entry in the symbol table.</summary>
    private sealed record Entry(Step7Program Program, Step7Block Block, Step7Symbol? Symbol)
    {
        public bool Is(string name, NameSelector selector)
        {
            return string.Equals(Block.Name, name.Replace(" ", string.Empty), StringComparison.OrdinalIgnoreCase)
                || selector.Matches(Block.Name)
                || (Symbol != null && selector.Matches(Symbol.Name));
        }
    }

    private static List<Entry> Entries(Step7Project project, ReaderRequest request, CancellationToken cancellationToken)
    {
        var entries = new List<Entry>();
        foreach (var program in Programs(project, request, cancellationToken))
        {
            var symbols = new Dictionary<string, Step7Symbol>(StringComparer.OrdinalIgnoreCase);
            foreach (var symbol in program.Symbols)
            {
                symbols.TryAdd(symbol.Address.Replace(" ", string.Empty), symbol);
            }

            entries.AddRange(program.Blocks.Select(b => new Entry(program, b, symbols.GetValueOrDefault(b.Name))));
        }

        return entries;
    }

    private static JsonObject DescribeBlock(Entry entry)
    {
        var block = entry.Block;
        var node = new JsonObject
        {
            ["block"] = block.Name,
            ["program"] = entry.Program.Name,
            ["type"] = block.Type,
            ["number"] = block.Number
        };
        void Add(string key, string? value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                node[key] = value.Trim();
            }
        }

        Add("symbol", entry.Symbol?.Name);
        Add("language", block.Language);
        Add("title", block.Title);
        Add("comment", string.IsNullOrWhiteSpace(block.Comment) ? entry.Symbol?.Comment : block.Comment);
        Add("headerName", block.HeaderName);
        Add("family", block.Family);
        Add("author", block.Author);
        Add("version", block.Version);
        node["modified"] = Time(block.Modified);
        node["codeLength"] = block.CodeLength;
        node["knowHowProtected"] = block.IsKnowHowProtected;
        return node;
    }

    private static JsonObject Blocks(Step7Project project, ReaderRequest request, CancellationToken cancellationToken)
    {
        var types = ReaderObjects.SplitList(request.Text("type"), "type")?.Select(t => t.ToUpperInvariant()).ToHashSet(StringComparer.Ordinal);
        var name = request.Text("name");
        var names = name == null ? null : NameSelector.Parse(name);
        var selected = Entries(project, request, cancellationToken)
            .Where(e => types == null || types.Contains(e.Block.Type))
            .Where(e => names == null || e.Is(name!, names))
            .ToList();
        return ReaderOnline.Page(selected, request, 500, DescribeBlock);
    }

    /// <summary>The blocks that the argument block names: type and number (FC2), symbol, list or wildcard, in the chosen programs.</summary>
    private static List<Entry> Resolve(
        Step7Project project, ReaderRequest request, int max, Func<Step7Block, bool> allowed, string allowedText, CancellationToken cancellationToken)
    {
        var text = request.Text("block") ?? throw new ReaderArgumentException("block is required: type and number (FC2) or symbol; blocks lists them.");
        var all = Entries(project, request, cancellationToken);
        var found = new List<Entry>();
        var missing = new List<string>();
        foreach (var part in ReaderOnline.SplitNames(text, "block"))
        {
            var name = part.Trim('"').Trim();
            var selector = NameSelector.Parse(name);
            var matches = all.Where(e => e.Is(name, selector)).ToList();
            var fitting = matches.Where(e => allowed(e.Block)).ToList();
            if (matches.Count > 0 && fitting.Count == 0)
            {
                throw new ReaderArgumentException(matches[0].Block.Name + ": this operation takes " + allowedText + ".");
            }

            if (fitting.Count == 0)
            {
                missing.Add(name);
            }

            found.AddRange(fitting.Where(e => !found.Contains(e)));
        }

        if (missing.Count > 0 || found.Count == 0)
        {
            throw new ReaderNotFoundException("No block '" + (missing.Count > 0 ? string.Join(", ", missing) : text) + "' in the project. Blocks: "
                + Preview(all.Where(e => allowed(e.Block)).Select(e => e.Block.Name).Distinct()) + ".");
        }

        if (found.Count > max)
        {
            var several = found.Select(e => e.Program.Name).Distinct().Count() > 1;
            throw new ReaderArgumentException("block names " + found.Count + " blocks ("
                + Preview(found.Select(e => (several ? e.Program.Name + ": " : string.Empty) + e.Block.Name)) + "); this operation takes "
                + (max == 1 ? "one" : "at most " + max + " per call") + (several ? ". Pass program." : ". Narrow block."));
        }

        return found;
    }

    private static JsonObject BlockSource(Step7Project project, ReaderRequest request, CancellationToken cancellationToken)
    {
        var mnemonics = Mnemonics(request);
        var items = new JsonArray();
        foreach (var entry in Resolve(project, request, MaxBlocksPerCall, _ => true, "every block", cancellationToken))
        {
            var block = entry.Block;
            var node = DescribeBlock(entry);
            if (block.Declaration.Length > 0)
            {
                node["declaration"] = Lines(block.Declaration);
            }

            // SCL: the text comes from a source of the program; the compiled code follows as statement list.
            if (block.Source.Length > 0)
            {
                node["sclSource"] = Lines(block.Source);
                node["sourceName"] = block.SourceName;
            }

            var code = block.ToText(mnemonics);
            if (code.Length > 0)
            {
                node["source"] = code;
            }

            if (block.IsKnowHowProtected && code.Length == 0)
            {
                node["note"] = "The block is know-how protected.";
            }
            else if (block.Declaration.Length == 0 && block.Source.Length == 0 && code.Length == 0)
            {
                node["note"] = "The project holds no text and no compiled code of this block.";
            }

            items.Add(node);
        }

        return new JsonObject { ["count"] = items.Count, ["items"] = items };
    }

    internal static JsonObject DescribeValue(Step7DataValue value)
    {
        var node = new JsonObject
        {
            ["name"] = value.Name,
            ["dataType"] = value.DataType,
            ["address"] = value.Address,
            ["value"] = value.ActualValue
        };
        if (value.InitialValue.Length > 0)
        {
            node["initialValue"] = value.InitialValue;
        }

        if (value.Comment.Length > 0)
        {
            node["comment"] = value.Comment;
        }

        return node;
    }

    private static JsonObject DbValues(Step7Project project, ReaderRequest request, CancellationToken cancellationToken)
    {
        var entry = Resolve(project, request, 1, b => b.Type == "DB", "DB blocks", cancellationToken)[0];
        var names = request.Text("name") is { } text ? NameSelector.Parse(text) : null;
        var values = entry.Block.Values;
        var result = ReaderOnline.Page(values.Where(v => names == null || names.Matches(v.Name)).ToList(), request, 500, DescribeValue);
        result["block"] = DescribeBlock(entry);
        result["variableCount"] = values.Count;
        return result;
    }

    private static JsonObject Symbols(Step7Project project, ReaderRequest request, CancellationToken cancellationToken)
    {
        var names = request.Text("name") is { } text ? NameSelector.Parse(text) : null;
        var selected = Programs(project, request, cancellationToken)
            .SelectMany(p => p.Symbols.Select(s => (Program: p, Symbol: s)))
            .Where(s => names == null || names.Matches(s.Symbol.Name) || names.Matches(s.Symbol.Address)
                || names.Matches(s.Symbol.Address.Replace(" ", string.Empty)))
            .ToList();
        return ReaderOnline.Page(selected, request, 500, s =>
        {
            var node = new JsonObject
            {
                ["name"] = s.Symbol.Name,
                ["address"] = s.Symbol.Address,
                ["dataType"] = s.Symbol.DataType,
                ["program"] = s.Program.Name
            };
            if (s.Symbol.Comment.Length > 0)
            {
                node["comment"] = s.Symbol.Comment;
            }

            return node;
        });
    }

    /// <summary>sources: the list, the text of the sources that name selects, or with targetPath all sources as files.</summary>
    private static JsonObject Sources(Step7Project project, ReaderRequest request, CancellationToken cancellationToken)
    {
        if (request.Text("targetPath") is { } targetPath)
        {
            if (request.Text("name") != null || request.Text("program") != null)
            {
                throw new ReaderArgumentException("targetPath exports all sources of the project; leave out name and program.");
            }

            var folder = Path.GetFullPath(targetPath);
            var files = project.ExportSources(folder, cancellationToken);
            return new JsonObject
            {
                ["targetPath"] = folder,
                ["count"] = files.Count,
                ["files"] = new JsonArray(files.Select(f => (JsonNode)Path.GetRelativePath(folder, f)).ToArray())
            };
        }

        var names = request.Text("name") is { } text ? NameSelector.Parse(text) : null;
        var all = Programs(project, request, cancellationToken).SelectMany(p => p.Sources.Select(s => (Program: p, Source: s))).ToList();
        var selected = all.Where(s => names == null || names.Matches(s.Source.Name)).ToList();
        if (names != null && selected.Count == 0)
        {
            throw new ReaderNotFoundException("No source '" + names.Text + "' in the project. Sources: " + Preview(all.Select(s => s.Source.Name)) + ".");
        }

        return ReaderOnline.Page(selected, request, names == null ? 500 : MaxBlocksPerCall, s =>
        {
            var node = new JsonObject
            {
                ["name"] = s.Source.Name,
                ["program"] = s.Program.Name,
                ["language"] = s.Source.Language,
                ["lines"] = s.Source.Text.Split('\n').Length
            };
            if (names != null)
            {
                node["text"] = Lines(s.Source.Text);
            }

            return node;
        });
    }

    private static bool TextFormat(ReaderRequest request)
    {
        var format = request.Text("format") ?? "json";
        if (format != "json" && format != "text")
        {
            throw new ReaderArgumentException("format must be json or text, not '" + format + "'.");
        }

        return format == "text";
    }

    private static JsonObject Hardware(Step7Project project, ReaderRequest request, CancellationToken cancellationToken)
    {
        var names = request.Text("name") is { } text ? NameSelector.Parse(text) : null;
        if (TextFormat(request))
        {
            if (names != null)
            {
                throw new ReaderArgumentException("format text shows all stations; leave out name, or use format json.");
            }

            var all = project.GetHardware(cancellationToken);
            return new JsonObject { ["count"] = all.Stations.Count, ["text"] = all.ToText() };
        }

        var hardware = project.GetHardware(cancellationToken).Stations;
        var stations = hardware.Where(s => names == null || names.Matches(s.Name)).ToList();
        if (names != null && stations.Count == 0)
        {
            throw new ReaderNotFoundException("No station '" + names.Text + "' in the project. Stations: " + Preview(hardware.Select(s => s.Name)) + ".");
        }

        return new JsonObject
        {
            ["count"] = stations.Count,
            ["stations"] = new JsonArray(stations.Select(s => (JsonNode)s.ToJson()).ToArray())
        };
    }

    private static JsonObject Networks(Step7Project project, ReaderRequest request, CancellationToken cancellationToken)
    {
        var asText = TextFormat(request);
        var networks = project.GetNetworks(cancellationToken);
        if (asText)
        {
            return new JsonObject { ["text"] = networks.ToText() };
        }

        return new JsonObject
        {
            ["subnets"] = new JsonArray(networks.Subnets.Select(s => (JsonNode)s.ToJson()).ToArray()),
            ["connections"] = new JsonArray(networks.Connections.Select(c => (JsonNode)c.ToJson()).ToArray()),
            ["connectionUses"] = new JsonArray(project.GetConnectionUses(cancellationToken).Select(u => (JsonNode)u.ToJson()).ToArray())
        };
    }
}
