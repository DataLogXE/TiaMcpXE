// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using OpenPEData;
using OpenPEData.Projects.Tia;

namespace TiaMcpXE.OfflineReader;

/// <summary>
/// Operation compare: the saved states of two project files (two folders, a folder and an archive, two archives).
/// The files are loaded one after the other and only a hash of each object is kept, so the memory need is that of
/// one file. With one of block, tagTable, dataType or screen the result also has the changed lines of these objects.
/// </summary>
internal static class ReaderCompare
{
    private const int MaxDiffObjects = 20;

    private const int MaxDiffLines = 400;

    private const long MaxLcsCells = 4_000_000;

    public static void Run(ReaderRequest request, JsonObject response, CancellationToken cancellationToken)
    {
        var otherPath = request.Text("otherPath")
            ?? throw new ReaderArgumentException("compare needs otherPath: the project folder, project file or archive to compare with.");
        var selectors = new[] { "block", "tagTable", "dataType", "screen" }.Where(k => request.Text(k) != null).ToArray();
        if (selectors.Length > 1)
        {
            throw new ReaderArgumentException("Give only one of block, tagTable, dataType and screen, not " + string.Join(" and ", selectors) + ".");
        }

        var selectedKind = selectors.Length == 1 ? selectors[0] : null;
        var names = selectedKind != null ? NameSelector.Parse(request.Text(selectedKind)!) : null;
        var options = new OpenOptions { AllowUnknownVersion = request.Flag("allowUnknownVersion") };

        var left = Load(request.Path, options, selectedKind, names, cancellationToken);
        var right = Load(otherPath, options, selectedKind, names, cancellationToken);
        response["file"] = left.File;
        response["readState"] = left.ReadState;

        var paired = new JsonArray();
        Pair(left.Plcs, right, "plc", paired);
        Pair(left.Hmis, right, "hmi", paired);

        var device = request.Text("device");
        var leftEntries = Select(left, device, selectedKind, names);
        var rightEntries = Select(right, device, selectedKind, names);
        if (device != null && leftEntries.Count == 0 && rightEntries.Count == 0 && !left.Owners(device) && !right.Owners(device))
        {
            throw new ReaderNotFoundException(
                "No device, PLC or HMI '" + device + "' in either file. Devices: " + ReaderOperations.Join(left.Devices.Keys.Concat(right.Devices.Keys).Distinct()) + ".");
        }

        if (names != null && leftEntries.Count == 0 && rightEntries.Count == 0)
        {
            throw new ReaderNotFoundException("No " + selectedKind + " '" + names.Text + "' in either file.");
        }

        var differences = new JsonArray();
        var diffs = new JsonArray();
        int added = 0, removed = 0, changed = 0, unchanged = 0;
        var diffsLeftOut = 0;
        var groups = leftEntries.Concat(rightEntries)
            .Select(e => (e.Owner, e.Kind))
            .Distinct()
            .OrderBy(g => g.Owner, StringComparer.OrdinalIgnoreCase)
            .ThenBy(g => Array.IndexOf(ReaderSearch.Kinds, g.Kind));
        foreach (var (owner, kind) in groups)
        {
            var before = leftEntries.Where(e => e.Owner == owner && e.Kind == kind).ToDictionary(e => e.Name, StringComparer.OrdinalIgnoreCase);
            var after = rightEntries.Where(e => e.Owner == owner && e.Kind == kind).ToDictionary(e => e.Name, StringComparer.OrdinalIgnoreCase);
            var onlyOther = after.Keys.Where(n => !before.ContainsKey(n)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            var onlyPath = before.Keys.Where(n => !after.ContainsKey(n)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            var different = before.Keys.Where(n => after.TryGetValue(n, out var o) && o.Hash != before[n].Hash).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
            var same = before.Count - onlyPath.Count - different.Count;
            added += onlyOther.Count;
            removed += onlyPath.Count;
            changed += different.Count;
            unchanged += same;
            if (onlyOther.Count + onlyPath.Count + different.Count > 0)
            {
                differences.Add(new JsonObject
                {
                    ["device"] = owner,
                    ["kind"] = kind,
                    ["onlyInPath"] = Names(onlyPath),
                    ["onlyInOther"] = Names(onlyOther),
                    ["changed"] = Names(different),
                    ["unchanged"] = same
                });
            }

            foreach (var name in different)
            {
                if (before[name].Lines == null || after[name].Lines == null)
                {
                    continue;
                }

                if (diffs.Count >= MaxDiffObjects)
                {
                    diffsLeftOut++;
                    continue;
                }

                var lines = Diff(before[name].Lines!, after[name].Lines!, out var total);
                diffs.Add(new JsonObject
                {
                    ["device"] = owner,
                    ["kind"] = kind,
                    ["name"] = name,
                    ["changedLines"] = total,
                    ["truncated"] = total > lines.Count,
                    ["lines"] = new JsonArray(lines.Select(l => (JsonNode)l).ToArray())
                });
            }
        }

        var data = new JsonObject
        {
            ["other"] = new JsonObject
            {
                ["path"] = otherPath,
                ["file"] = right.File,
                ["readState"] = right.ReadState
            }
        };
        JsonObject? devices = null;
        if (selectedKind == null)
        {
            devices = CompareDevices(left, right, device);
        }

        var devicesDiffer = devices != null
            && (((JsonArray)devices["onlyInPath"]!).Count + ((JsonArray)devices["onlyInOther"]!).Count + ((JsonArray)devices["changed"]!).Count) > 0;
        data["identical"] = added + removed + changed == 0 && !devicesDiffer;
        data["counts"] = new JsonObject
        {
            ["onlyInPath"] = removed,
            ["onlyInOther"] = added,
            ["changed"] = changed,
            ["unchanged"] = unchanged
        };
        if (paired.Count > 0)
        {
            data["paired"] = paired;
        }

        if (devices != null)
        {
            data["devices"] = devices;
        }

        data["differences"] = differences;
        if (selectedKind != null)
        {
            data["diffs"] = diffs;
            if (diffsLeftOut > 0)
            {
                data["diffsLeftOut"] = diffsLeftOut;
            }
        }

        response["data"] = data;
    }

    private static JsonArray Names(IEnumerable<string> names)
    {
        return new JsonArray(names.Select(n => (JsonNode)n).ToArray());
    }

    /// <summary>
    /// When each file has exactly one PLC (or HMI) and their names differ, the objects are compared under the name
    /// of the first file; a project that was only renamed would otherwise show every object as added and removed.
    /// </summary>
    private static void Pair(List<string> leftOwners, Snapshot right, string ownerKind, JsonArray paired)
    {
        var rightOwners = ownerKind == "plc" ? right.Plcs : right.Hmis;
        if (leftOwners.Count != 1 || rightOwners.Count != 1 || ReaderOperations.Same(leftOwners[0], rightOwners[0]))
        {
            return;
        }

        var from = rightOwners[0];
        foreach (var entry in right.Entries.Where(e => e.Owner == from && e.OwnerKind == ownerKind))
        {
            entry.Owner = leftOwners[0];
        }

        paired.Add(new JsonObject { ["kind"] = ownerKind, ["path"] = leftOwners[0], ["other"] = from });
    }

    private static List<Entry> Select(Snapshot snapshot, string? device, string? kind, NameSelector? names)
    {
        return snapshot.Entries
            .Where(e => device == null || ReaderOperations.Same(e.Owner, device) || ReaderOperations.Same(e.Device, device))
            .Where(e => kind == null || (e.Kind == kind && names!.Matches(e.Name)))
            .ToList();
    }

    private static JsonObject CompareDevices(Snapshot left, Snapshot right, string? device)
    {
        bool Wanted(string name, Snapshot owner) => device == null || ReaderOperations.Same(name, device) || owner.OwnersOf(name).Any(o => ReaderOperations.Same(o, device));
        var before = left.Devices.Where(d => Wanted(d.Key, left)).ToDictionary(d => d.Key, d => d.Value, StringComparer.OrdinalIgnoreCase);
        var after = right.Devices.Where(d => Wanted(d.Key, right)).ToDictionary(d => d.Key, d => d.Value, StringComparer.OrdinalIgnoreCase);
        var changed = before.Keys.Where(n => after.TryGetValue(n, out var o) && o != before[n]).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        var hardwareDiffs = new JsonArray();
        foreach (var name in changed.Take(MaxDiffObjects))
        {
            if (!left.DeviceLines.TryGetValue(name, out var leftLines) || !right.DeviceLines.TryGetValue(name, out var rightLines))
            {
                continue;
            }

            var lines = Diff(leftLines, rightLines, out var total);
            hardwareDiffs.Add(new JsonObject
            {
                ["device"] = name,
                ["changedLines"] = total,
                ["truncated"] = total > lines.Count,
                ["lines"] = new JsonArray(lines.Select(l => (JsonNode)l).ToArray())
            });
        }

        return new JsonObject
        {
            ["onlyInPath"] = Names(before.Keys.Where(n => !after.ContainsKey(n)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)),
            ["onlyInOther"] = Names(after.Keys.Where(n => !before.ContainsKey(n)).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)),
            ["changed"] = Names(changed),
            ["hardwareDiffs"] = hardwareDiffs
        };
    }

    private static Snapshot Load(string path, OpenOptions options, string? selectedKind, NameSelector? names, CancellationToken cancellationToken)
    {
        using var lease = ProjectCache.Acquire(path, options, cancellationToken);
        var project = lease.Project;
        var snapshot = new Snapshot
        {
            File = ReaderOperations.DescribeFile(project.Info, project.Version, project.Warnings),
            ReadState = ReaderOperations.DescribeReadState(project.GetReadState())
        };
        var content = project.GetContent(cancellationToken);
        foreach (var device in content.Devices)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // The device JSON holds its PLC and HMI content too; only type and hardware make up the device here.
            var hardware = (device.Json as JsonObject)?["hardware"];
            snapshot.Devices[device.Name] = Hash((device.TypeName ?? string.Empty) + "\n" + (hardware?.ToJsonString() ?? string.Empty));
            if (selectedKind == null)
            {
                var lines = new List<string> { "typeName = " + device.TypeName };
                if (hardware != null)
                {
                    Flatten(hardware, "hardware", lines);
                }

                snapshot.DeviceLines[device.Name] = lines;
            }

            snapshot.Plcs.AddRange(device.Plcs.Select(p => p.Name));
            snapshot.Hmis.AddRange(device.Hmis.Select(h => h.Name));
            snapshot.DeviceOwners[device.Name] = device.Plcs.Select(p => p.Name).Concat(device.Hmis.Select(h => h.Name)).ToList();
            var one = new[] { device };
            foreach (var kind in ReaderSearch.Kinds)
            {
                var ownerKind = kind == "screen" || kind == "hmiTagTable" ? "hmi" : "plc";
                foreach (var (owner, name, item) in ReaderOperations.ContentObjects(one, kind))
                {
                    var entry = new Entry
                    {
                        Device = device.Name,
                        OwnerKind = ownerKind,
                        Owner = owner,
                        Kind = kind,
                        Name = name,
                        Hash = Hash(item.Json.ToJsonString())
                    };
                    if (kind == selectedKind && names!.Matches(name))
                    {
                        entry.Lines = new List<string>();
                        Flatten(item.Json, string.Empty, entry.Lines);
                    }

                    snapshot.Entries.Add(entry);
                }
            }
        }

        return snapshot;
    }

    private static string Hash(string text)
    {
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    /// <summary>
    /// One line per value: "path = value"; a text of several lines (SCL code, a script) gives "path | line" for each
    /// of its lines, so that an inserted line does not shift the others.
    /// </summary>
    private static void Flatten(JsonNode? node, string path, List<string> lines)
    {
        switch (node)
        {
            case JsonObject item:
                foreach (var pair in item)
                {
                    Flatten(pair.Value, path.Length == 0 ? pair.Key : path + "." + pair.Key, lines);
                }

                break;
            case JsonArray array:
                for (var i = 0; i < array.Count; i++)
                {
                    Flatten(array[i], path + "[" + ReaderSearch.ElementLabel(array[i], i) + "]", lines);
                }

                break;
            case JsonValue value when value.TryGetValue<string>(out var text) && text.IndexOf('\n') >= 0:
                foreach (var line in text.Split('\n'))
                {
                    lines.Add(path + " | " + line.TrimEnd('\r'));
                }

                break;
            case JsonValue value when value.TryGetValue<string>(out var text):
                lines.Add(path + " = " + text);
                break;
            case null:
                break;
            default:
                lines.Add(path + " = " + node.ToJsonString());
                break;
        }
    }

    /// <summary>The lines only the first ("- ") or only the second ("+ ") list has, in their order; at most MaxDiffLines.</summary>
    private static List<string> Diff(List<string> before, List<string> after, out int total)
    {
        var start = 0;
        while (start < before.Count && start < after.Count && before[start] == after[start])
        {
            start++;
        }

        var endBefore = before.Count;
        var endAfter = after.Count;
        while (endBefore > start && endAfter > start && before[endBefore - 1] == after[endAfter - 1])
        {
            endBefore--;
            endAfter--;
        }

        var n = endBefore - start;
        var m = endAfter - start;
        var result = new List<string>();
        if ((long)n * m > MaxLcsCells)
        {
            // Too large for the table: report the lines by their number of occurrences instead of by position.
            var counts = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var j = 0; j < m; j++)
            {
                counts[after[start + j]] = counts.TryGetValue(after[start + j], out var c) ? c + 1 : 1;
            }

            for (var i = 0; i < n; i++)
            {
                var line = before[start + i];
                if (counts.TryGetValue(line, out var c) && c > 0)
                {
                    counts[line] = c - 1;
                }
                else
                {
                    result.Add("- " + line);
                }
            }

            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 0; i < n; i++)
            {
                seen[before[start + i]] = seen.TryGetValue(before[start + i], out var c) ? c + 1 : 1;
            }

            for (var j = 0; j < m; j++)
            {
                var line = after[start + j];
                if (seen.TryGetValue(line, out var c) && c > 0)
                {
                    seen[line] = c - 1;
                }
                else
                {
                    result.Add("+ " + line);
                }
            }
        }
        else
        {
            var table = new int[n + 1, m + 1];
            for (var i = n - 1; i >= 0; i--)
            {
                for (var j = m - 1; j >= 0; j--)
                {
                    table[i, j] = before[start + i] == after[start + j]
                        ? table[i + 1, j + 1] + 1
                        : Math.Max(table[i + 1, j], table[i, j + 1]);
                }
            }

            int x = 0, y = 0;
            while (x < n && y < m)
            {
                if (before[start + x] == after[start + y])
                {
                    x++;
                    y++;
                }
                else if (table[x + 1, y] >= table[x, y + 1])
                {
                    result.Add("- " + before[start + x++]);
                }
                else
                {
                    result.Add("+ " + after[start + y++]);
                }
            }

            while (x < n)
            {
                result.Add("- " + before[start + x++]);
            }

            while (y < m)
            {
                result.Add("+ " + after[start + y++]);
            }
        }

        total = result.Count;
        return result.Count > MaxDiffLines ? result.GetRange(0, MaxDiffLines) : result;
    }

    private sealed class Entry
    {
        public string Device { get; set; } = string.Empty;

        public string OwnerKind { get; set; } = string.Empty;

        public string Owner { get; set; } = string.Empty;

        public string Kind { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;

        public string Hash { get; set; } = string.Empty;

        public List<string>? Lines { get; set; }
    }

    private sealed class Snapshot
    {
        public JsonObject File { get; set; } = new JsonObject();

        public JsonObject ReadState { get; set; } = new JsonObject();

        public List<string> Plcs { get; } = new List<string>();

        public List<string> Hmis { get; } = new List<string>();

        public Dictionary<string, string> Devices { get; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public Dictionary<string, List<string>> DeviceOwners { get; } = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Type and hardware of each device as 'path = value' lines, for the hardware diffs of changed devices.</summary>
        public Dictionary<string, List<string>> DeviceLines { get; } = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);

        public List<Entry> Entries { get; } = new List<Entry>();

        public bool Owners(string name)
        {
            return Devices.ContainsKey(name) || Plcs.Concat(Hmis).Any(o => ReaderOperations.Same(o, name));
        }

        public IEnumerable<string> OwnersOf(string device)
        {
            return DeviceOwners.TryGetValue(device, out var owners) ? owners : Enumerable.Empty<string>();
        }
    }
}
