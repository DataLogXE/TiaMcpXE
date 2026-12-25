// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Text.Json.Nodes;
using OpenPEData;
using OpenPEData.Projects.Tia;

namespace TiaMcpXE.OfflineReader;

/// <summary>
/// The read operations of TiaProjectFile. Each one fills the response with <c>file</c> (what the path is),
/// <c>readState</c> (which saved state was read; null when the project was not loaded) and <c>data</c>.
/// </summary>
internal static class ReaderOperations
{
    public static void Run(ReaderRequest request, JsonObject response, CancellationToken cancellationToken)
    {
        if (string.Equals(request.Operation, SelfTest.Operation, StringComparison.Ordinal))
        {
            response["data"] = SelfTest.Run(request, cancellationToken);
            return;
        }

        if (ReaderOnline.Handles(request.Operation))
        {
            ReaderOnline.Run(request, response, cancellationToken);
            return;
        }

        if (ReaderStep7.Handles(request.Operation))
        {
            ReaderStep7.Run(request, response, cancellationToken);
            return;
        }

        if (string.IsNullOrWhiteSpace(request.Path))
        {
            throw new ReaderArgumentException("The request has no path.");
        }

        if (string.Equals(request.Operation, "probe", StringComparison.Ordinal))
        {
            Probe(request, response);
            return;
        }

        if (string.Equals(request.Operation, "compare", StringComparison.Ordinal))
        {
            ReaderCompare.Run(request, response, cancellationToken);
            return;
        }

        var options = new OpenOptions { AllowUnknownVersion = request.Flag("allowUnknownVersion") };
        using var lease = ProjectCache.Acquire(request.Path, options, cancellationToken);
        var project = lease.Project;
        response["file"] = DescribeFile(project.Info, project.Version, project.Warnings);
        response["readState"] = DescribeReadState(project.GetReadState());
        response["data"] = request.Operation switch
        {
            "readState" => (JsonNode?)null,
            "structure" => TextFormat(request)
                ? new JsonObject { ["format"] = "text", ["text"] = project.ToText(TiaContent.Structure, cancellationToken) }
                : Structure(project, cancellationToken),
            "content" => Content(project, request, cancellationToken),
            "xref" => CrossReferences(project, request, cancellationToken),
            "programInfo" => ProgramInfo(project, request, cancellationToken),
            "communication" => Communication(project, request, cancellationToken),
            "sources" => Sources(project, request, cancellationToken),
            "search" => ReaderSearch.Run(project, request, cancellationToken),
            "kinds" => ReaderObjects.Kinds(Root(project, cancellationToken), request),
            "list" => ReaderObjects.List(Root(project, cancellationToken), request),
            "get" => ReaderObjects.Get(Root(project, cancellationToken), request),
            "render" => ReaderRender.Run(Root(project, cancellationToken), request),
            "simaticMl" => SimaticMl(project, request, cancellationToken),
            "verify" => TextFormat(request)
                ? new JsonObject
                {
                    ["format"] = "text",
                    ["ok"] = project.IsIntact(cancellationToken),
                    ["text"] = project.ToText(TiaContent.Integrity, cancellationToken)
                }
                : project.Verify(cancellationToken),
            _ => throw new ReaderArgumentException("Unknown operation '" + request.Operation + "'.")
        };
    }

    /// <summary>format: json (default) or text, the report as OpenPEData prints it (structure, verify).</summary>
    private static bool TextFormat(ReaderRequest request)
    {
        var format = request.Text("format") ?? "json";
        if (format != "json" && format != "text")
        {
            throw new ReaderArgumentException("format must be json or text, not '" + format + "'.");
        }

        return format == "text";
    }

    /// <summary>
    /// simaticMl: the LAD and FBD networks of code blocks as SimaticML (FlgNet, as an Openness export holds them), one
    /// XML text per network; networks in other languages have no xml.
    /// </summary>
    private static JsonObject SimaticMl(TiaProject project, ReaderRequest request, CancellationToken cancellationToken)
    {
        var all = project.GetLadFbdSimaticMl(cancellationToken);
        var names = request.Text("block") is { } blockText ? NameSelector.Parse(blockText) : null;
        var withXml = all.Where(b => b.Value.Any(n => n != null)).Select(b => b.Key).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        var selected = names == null
            ? withXml
            : all.Keys.Where(names.Matches).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        if (names != null && selected.Count == 0)
        {
            throw new ReaderNotFoundException("No code block '" + names.Text + "'. Blocks with LAD or FBD networks: "
                + (withXml.Count == 0 ? "none" : string.Join(", ", withXml.Take(30)) + (withXml.Count > 30 ? ", ..." : string.Empty)) + ".");
        }

        var maxItems = (int)request.Number("maxItems", 10, 1, 1000);
        var offset = ReaderObjects.Cursor(request.Text("cursor"), selected.Count);
        var page = selected.Skip(offset).Take(maxItems).ToList();
        var result = new JsonObject
        {
            ["count"] = selected.Count,
            ["offset"] = offset,
            ["returned"] = page.Count,
            ["items"] = new JsonArray(page.Select(name =>
            {
                var networks = all[name];
                return (JsonNode)new JsonObject
                {
                    ["block"] = name,
                    ["networkCount"] = networks.Count,
                    ["ladFbdNetworks"] = networks.Count(n => n != null),
                    ["networks"] = new JsonArray(networks.Select((xml, index) =>
                    {
                        var network = new JsonObject { ["number"] = index + 1 };
                        if (xml != null)
                        {
                            network["xml"] = xml;
                        }
                        else
                        {
                            network["note"] = "no LAD or FBD network (read it with content)";
                        }

                        return (JsonNode)network;
                    }).ToArray())
                };
            }).ToArray())
        };
        if (offset + page.Count < selected.Count)
        {
            result["nextCursor"] = (offset + page.Count).ToString(System.Globalization.CultureInfo.InvariantCulture);
        }

        if (names != null)
        {
            var missing = names.Missing(all.Keys).ToArray();
            if (missing.Length > 0)
            {
                result["missing"] = new JsonArray(missing.Select(m => (JsonNode)m).ToArray());
            }
        }

        return result;
    }

    /// <summary>The whole tree of the reader (devices, project lists, library, faceplates); computed once per project.</summary>
    internal static JsonObject Root(TiaProject project, CancellationToken cancellationToken)
    {
        return (JsonObject)project.GetContent(cancellationToken).Json;
    }

    private static void Probe(ReaderRequest request, JsonObject response)
    {
        var info = TiaProject.Probe(request.Path);
        response["readState"] = null;
        if (info == null)
        {
            response["file"] = new JsonObject { ["path"] = request.Path, ["recognized"] = false };
            response["data"] = new JsonObject
            {
                ["recognized"] = false,
                ["reason"] = NotRecognizedReason(request.Path),
                ["supportedVersions"] = SupportedVersions()
            };
            return;
        }

        response["file"] = DescribeFile(info, info.Version, Array.Empty<string>());
        response["data"] = new JsonObject
        {
            ["recognized"] = true,
            ["versionSupported"] = info.Version?.IsSupported,
            ["supportedVersions"] = SupportedVersions()
        };
    }

    /// <summary>Why a path is no TIA project or library, from its name and content, for the probe result.</summary>
    private static string NotRecognizedReason(string path)
    {
        if (Directory.Exists(path))
        {
            return "The folder has no TIA project or library file (.apNN, .alNN; multiuser session: .amcNN, .alsNN) together with its System\\PEData.plf.";
        }

        var extension = System.IO.Path.GetExtension(path);
        if (!System.Text.RegularExpressions.Regex.IsMatch(extension, @"^\.(z?ap|z?al|amc|als)\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
        {
            return "'" + extension + "' is no TIA file type: expected a project or library folder, a .apNN/.alNN file in it, a multiuser session (.amcNN/.alsNN), or a "
                + ".zapNN/.zalNN archive.";
        }

        return extension.StartsWith(".z", StringComparison.OrdinalIgnoreCase)
            ? "The file has a TIA archive name but no readable archive content (damaged or no TIA archive)."
            : "The " + extension + " file was found, but its folder has no System\\PEData.plf, so it is no complete project or library.";
    }

    private static JsonArray SupportedVersions()
    {
        return new JsonArray(TiaVersion.Supported.Select(v => (JsonNode)v.ToString()).ToArray());
    }

    internal static JsonObject DescribeFile(TiaProjectInfo info, TiaVersion? version, IReadOnlyList<string> warnings)
    {
        var file = new JsonObject
        {
            ["path"] = info.Path,
            ["recognized"] = true,
            ["kind"] = info.Kind == TiaProjectKind.GlobalLibrary ? "globalLibrary" : "project",
            ["version"] = version?.ToString(),
            ["isArchive"] = info.IsArchive
        };
        if (warnings.Count > 0)
        {
            file["warnings"] = new JsonArray(warnings.Select(w => (JsonNode)w).ToArray());
        }

        return file;
    }

    internal static JsonObject DescribeReadState(ReadState state)
    {
        return new JsonObject
        {
            ["savedUtc"] = state.SavedUtc?.ToUniversalTime().ToString("o", System.Globalization.CultureInfo.InvariantCulture),
            ["saveId"] = state.SaveId,
            ["xrefCurrent"] = state.XrefCurrent,
            ["xrefSavepointId"] = state.XrefSavepointId,
            ["complete"] = state.IsComplete,
            ["uncommittedRecords"] = state.UncommittedRecords,
            ["trailingBytes"] = state.TrailingBytes
        };
    }

    /// <summary>Compact overview from the typed content: names and counts, no interfaces, code or screen items.</summary>
    private static JsonObject Structure(TiaProject project, CancellationToken cancellationToken)
    {
        var content = project.GetContent(cancellationToken);
        var devices = new JsonArray();
        foreach (var device in content.Devices)
        {
            var node = new JsonObject
            {
                ["name"] = device.Name,
                ["typeName"] = device.TypeName
            };
            AddIfPresent(node, "group", device.Group);
            if (device.Plcs.Count > 0)
            {
                node["plcs"] = new JsonArray(device.Plcs.Select(p => (JsonNode)DescribePlc(p)).ToArray());
            }

            if (device.Hmis.Count > 0)
            {
                node["hmis"] = new JsonArray(device.Hmis.Select(h => (JsonNode)DescribeHmi(h)).ToArray());
            }

            devices.Add(node);
        }

        var libraries = new JsonArray();
        foreach (var library in content.Libraries)
        {
            libraries.Add(new JsonObject
            {
                ["name"] = library.Name,
                ["libraryType"] = library.LibraryType,
                ["masterCopyCount"] = library.MasterCopyCount,
                ["typeKinds"] = TypeKindCounts(library.Types.Select(t => ReaderObjects.LibraryTypeKind(t.Type, t.Category))),
                ["types"] = new JsonArray(library.Types.Select(t => (JsonNode)new JsonObject
                {
                    ["name"] = t.Name,
                    ["typeKind"] = ReaderObjects.LibraryTypeKind(t.Type, t.Category),
                    ["folder"] = ObjectCatalog.Text(t.Json, "folderPath"),
                    ["type"] = t.Type,
                    ["category"] = t.Category,
                    ["defaultVersion"] = t.DefaultVersion,
                    ["latestVersion"] = t.LatestVersion,
                    ["instanceCount"] = t.InstanceCount,
                    ["outdatedInstances"] = t.OutdatedInstances
                }).ToArray())
            });
        }

        var issues = project.GetIssues(cancellationToken);
        var root = (JsonObject)content.Json;
        return new JsonObject
        {
            ["name"] = content.Name,
            ["objectCounts"] = ObjectCounts(root),
            ["faceplates"] = new JsonArray(ObjectCatalog.Array(root, "faceplates").Select(f => (JsonNode)new JsonObject
            {
                ["name"] = ObjectCatalog.Text(f, "name"),
                ["folder"] = ObjectCatalog.Text(f, "folderPath"),
                ["defaultVersion"] = ObjectCatalog.Text(f, "defaultVersion"),
                ["instanceCount"] = f["instanceCount"]?.DeepClone()
            }).ToArray()),
            ["readNext"] = "TiaProjectFile(list) with objectKind (see objectCounts) lists any kind; get with objectKind and name reads "
                + "objects in detail, e.g. objectKind faceplate for a faceplate type with its scripts.",
            ["languages"] = new JsonObject
            {
                ["active"] = new JsonArray(content.Languages.Active.Select(l => (JsonNode)l).ToArray()),
                ["editing"] = content.Languages.Editing,
                ["reference"] = content.Languages.Reference
            },
            ["deviceGroups"] = new JsonArray(content.DeviceGroups.Select(g => (JsonNode)g.Path).ToArray()),
            ["devices"] = devices,
            ["libraries"] = libraries,
            ["statistics"] = new JsonObject
            {
                ["records"] = content.Statistics.Records,
                ["objects"] = content.Statistics.Objects,
                ["deletedObjects"] = content.Statistics.DeletedObjects,
                ["hashErrors"] = content.Statistics.HashErrors
            },
            ["issues"] = new JsonArray(issues.Select(i => (JsonNode)new JsonObject
            {
                ["object"] = i.Object,
                ["key"] = i.Key,
                ["message"] = i.Message
            }).ToArray())
        };
    }

    /// <summary>Number of objects per object kind (kinds without objects left out).</summary>
    private static JsonObject ObjectCounts(JsonObject root)
    {
        var counts = new JsonObject();
        foreach (var kind in ObjectCatalog.Kinds)
        {
            var count = kind.Enumerate(root).Count();
            if (count > 0)
            {
                counts[kind.Name] = count;
            }
        }

        return counts;
    }

    private static JsonObject TypeKindCounts(IEnumerable<string> kinds)
    {
        var counts = new JsonObject();
        foreach (var group in kinds.GroupBy(k => k).OrderByDescending(g => g.Count()))
        {
            counts[group.Key] = group.Count();
        }

        return counts;
    }

    private static JsonObject DescribePlc(PlcSoftware plc)
    {
        var blocks = new JsonArray();
        foreach (var block in plc.Blocks)
        {
            var node = new JsonObject
            {
                ["name"] = block.Name,
                ["type"] = block.Type,
                ["number"] = block.Number,
                ["language"] = block.Language
            };
            AddIfPresent(node, "group", block.Group);
            AddIfPresent(node, "instanceOf", block.InstanceOf);
            if (block.IsKnowHowProtected)
            {
                node["knowHowProtected"] = true;
            }

            if (block.NetworkCount > 0)
            {
                node["networkCount"] = block.NetworkCount;
            }

            blocks.Add(node);
        }

        return new JsonObject
        {
            ["name"] = plc.Name,
            ["typeName"] = plc.TypeName,
            ["orderNumber"] = plc.OrderNumber,
            ["firmware"] = plc.Firmware,
            ["blocks"] = blocks,
            ["tagTables"] = new JsonArray(plc.TagTables.Select(t => (JsonNode)Named(t.Name, t.Group, "tagCount", t.Tags.Count)).ToArray()),
            ["dataTypes"] = new JsonArray(plc.DataTypes.Select(t => (JsonNode)Named(t.Name, t.Group, "memberCount", t.Members.Count)).ToArray())
        };
    }

    private static JsonObject DescribeHmi(HmiSoftware hmi)
    {
        var json = hmi.Json as JsonObject;
        var counts = new JsonObject();
        foreach (var key in new[] { "alarmClasses", "discreteAlarms", "analogAlarms", "textLists", "graphicLists", "scriptModules", "cycles", "dataLogs", "alarmLogs", "auditTrails", "runtimeLanguages", "recipes" })
        {
            if (json?[key] is JsonArray array && array.Count > 0)
            {
                counts[key] = array.Count;
            }
        }

        return new JsonObject
        {
            ["counts"] = counts,
            ["style"] = ObjectCatalog.Text(json?["style"], "name"),
            ["name"] = hmi.Name,
            ["typeName"] = hmi.TypeName,
            ["orderNumber"] = hmi.OrderNumber,
            ["firmware"] = hmi.Firmware,
            ["connections"] = new JsonArray(hmi.Connections.Select(c => (JsonNode)new JsonObject { ["name"] = c.Name, ["kind"] = c.Kind }).ToArray()),
            ["tagTables"] = new JsonArray(hmi.TagTables.Select(t => (JsonNode)Named(t.Name, t.Group, "tagCount", t.Tags.Count)).ToArray()),
            ["screens"] = new JsonArray(hmi.Screens.Select(s =>
            {
                var node = Named(s.Name, s.Group, "itemCount", s.Items.Count);
                node["width"] = s.Width;
                node["height"] = s.Height;
                return (JsonNode)node;
            }).ToArray())
        };
    }

    private static JsonObject Named(string name, string group, string countKey, int count)
    {
        var node = new JsonObject { ["name"] = name };
        AddIfPresent(node, "group", group);
        node[countKey] = count;
        return node;
    }

    private static void AddIfPresent(JsonObject node, string key, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            node[key] = value;
        }
    }

    /// <summary>
    /// The full JSON of the reader, or of one object: block, tagTable, dataType (PLC), screen (HMI), or the device
    /// alone. <c>device</c> limits the search to one device, PLC or HMI name.
    /// </summary>
    private static JsonNode Content(TiaProject project, ReaderRequest request, CancellationToken cancellationToken)
    {
        var device = request.Text("device");
        var selectors = new[] { "block", "tagTable", "dataType", "screen" }.Where(k => request.Text(k) != null).ToArray();
        if (selectors.Length > 1)
        {
            throw new ReaderArgumentException("Give only one of block, tagTable, dataType and screen, not " + string.Join(" and ", selectors) + ".");
        }

        if (selectors.Length == 0 && device == null)
        {
            return request.Flag("includeKeys")
                ? project.GetStructure(true, cancellationToken)
                : Root(project, cancellationToken).DeepClone();
        }

        var content = project.GetContent(cancellationToken);
        var devices = content.Devices
            .Where(d => device == null || Same(d.Name, device) || d.Plcs.Any(p => Same(p.Name, device)) || d.Hmis.Any(h => Same(h.Name, device)))
            .ToList();
        if (devices.Count == 0)
        {
            throw new ReaderNotFoundException("No device, PLC or HMI '" + device + "'. Devices: " + Join(content.Devices.Select(d => d.Name)) + ".");
        }

        if (selectors.Length == 0)
        {
            return Detach(devices[0].Json);
        }

        var selector = selectors[0];
        var names = NameSelector.Parse(request.Text(selector)!);
        var detail = request.Text("detail") ?? "full";
        if (detail != "full" && detail != "interface" && detail != "summary")
        {
            throw new ReaderArgumentException("detail must be summary, interface or full, not '" + detail + "'.");
        }

        var candidates = ContentObjects(devices, selector).ToList();
        var matches = candidates.Where(c => names.Matches(c.Name)).ToList();
        if (matches.Count == 0)
        {
            throw ReaderObjects.NotFound((JsonObject)content.Json, selector, names, candidates.Select(c => c.Name), device);
        }

        var result = new JsonObject
        {
            ["kind"] = selector,
            ["count"] = matches.Count,
            ["items"] = new JsonArray(matches.Select(m => (JsonNode)new JsonObject
            {
                ["device"] = m.Owner,
                ["object"] = WithResolvedScripts(Reduce(m.Item.Json, selector, detail), selector)
            }).ToArray())
        };
        var missing = names.Missing(matches.Select(m => m.Name)).ToArray();
        if (missing.Length > 0)
        {
            result["missing"] = new JsonArray(missing.Select(m => (JsonNode)m).ToArray());
        }

        return result;
    }

    /// <summary>Scripts of a screen in the form get gives them: codeResolved always, code only where the raw text differs.</summary>
    private static JsonNode WithResolvedScripts(JsonNode node, string selector)
    {
        if (selector == "screen")
        {
            ScriptText.AddResolved(node);
        }

        return node;
    }

    /// <summary>The objects of one kind (block, tagTable, dataType, screen, hmiTagTable) with the PLC or HMI that owns them.</summary>
    internal static IEnumerable<(string Owner, string Name, TiaContentObject Item)> ContentObjects(IEnumerable<TiaDevice> devices, string kind)
    {
        foreach (var device in devices)
        {
            foreach (var plc in device.Plcs)
            {
                var items = kind switch
                {
                    "block" => plc.Blocks.Select(b => (b.Name, (TiaContentObject)b)),
                    "tagTable" => plc.TagTables.Select(t => (t.Name, (TiaContentObject)t)),
                    "dataType" => plc.DataTypes.Select(t => (t.Name, (TiaContentObject)t)),
                    _ => Enumerable.Empty<(string, TiaContentObject)>()
                };
                foreach (var (name, item) in items)
                {
                    yield return (plc.Name, name, item);
                }
            }

            foreach (var hmi in device.Hmis)
            {
                var items = kind switch
                {
                    "screen" => hmi.Screens.Select(s => (s.Name, (TiaContentObject)s)),
                    "hmiTagTable" => hmi.TagTables.Select(t => (t.Name, (TiaContentObject)t)),
                    _ => Enumerable.Empty<(string, TiaContentObject)>()
                };
                foreach (var (name, item) in items)
                {
                    yield return (hmi.Name, name, item);
                }
            }
        }
    }

    /// <summary>
    /// detail full: the object as it is. interface: a block without its networks. summary: the header, with the title
    /// of each network (block), the member, tag and item names and their counts.
    /// </summary>
    private static JsonNode Reduce(JsonNode json, string kind, string detail)
    {
        var node = Detach(json);
        if (detail == "full" || node is not JsonObject item)
        {
            return node;
        }

        if (kind == "block")
        {
            if (detail == "interface")
            {
                var networkCount = (item["networks"] as JsonArray)?.Count;
                item.Remove("networks");
                if (networkCount.HasValue)
                {
                    item["networkCount"] = networkCount.Value;
                }

                return item;
            }

            if (item["networks"] is JsonArray networks)
            {
                item["networks"] = new JsonArray(networks.OfType<JsonObject>().Select(n => (JsonNode)new JsonObject
                {
                    ["index"] = n["index"]?.DeepClone(),
                    ["language"] = n["language"]?.DeepClone(),
                    ["title"] = n["title"]?.DeepClone(),
                    ["comment"] = n["comment"]?.DeepClone()
                }).ToArray());
            }

            if (item["interface"] is JsonArray sections)
            {
                item["interface"] = new JsonArray(sections.OfType<JsonObject>().Select(s => (JsonNode)new JsonObject
                {
                    ["section"] = s["section"]?.DeepClone(),
                    ["memberCount"] = (s["members"] as JsonArray)?.Count ?? 0
                }).ToArray());
            }

            ReplaceByNames(item, "members", "memberCount");
            return item;
        }

        if (detail == "interface")
        {
            return item;
        }

        ReplaceByNames(item, "tags", "tagCount");
        ReplaceByNames(item, "members", "memberCount");
        ReplaceByNames(item, "layers", "layerCount");
        if (item["items"] is JsonArray items)
        {
            item["itemCount"] = items.Count;
            item["items"] = new JsonArray(items.OfType<JsonObject>().Select(i => (JsonNode)new JsonObject
            {
                ["name"] = i["name"]?.DeepClone(),
                ["type"] = i["type"]?.DeepClone()
            }).ToArray());
        }

        return item;
    }

    private static void ReplaceByNames(JsonObject item, string key, string countKey)
    {
        if (item[key] is not JsonArray array)
        {
            return;
        }

        item[countKey] = array.Count;
        if (key == "layers")
        {
            item.Remove(key);
            return;
        }

        item[key] = new JsonArray(array.OfType<JsonObject>().Select(e => (JsonNode?)e["name"]?.DeepClone()).ToArray());
    }

    internal static JsonNode Detach(JsonNode node)
    {
        return node.DeepClone();
    }

    internal static bool Same(string? left, string right)
    {
        return string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
    }

    internal static string Join(IEnumerable<string> names)
    {
        var list = names.Where(n => !string.IsNullOrEmpty(n)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        const int max = 40;
        return list.Count == 0
            ? "none"
            : string.Join(", ", list.Take(max)) + (list.Count > max ? ", ... (" + list.Count + " in total)" : string.Empty);
    }

    /// <summary>XRef\XRef.db: references (optionally filtered by object name and device) and the used addresses.</summary>
    private static JsonNode CrossReferences(TiaProject project, ReaderRequest request, CancellationToken cancellationToken)
    {
        var xref = project.GetCrossReferences(cancellationToken);
        if (xref == null)
        {
            return new JsonObject
            {
                ["available"] = false,
                ["note"] = "The project has no XRef\\XRef.db. TIA Portal writes it when the project is compiled and saved."
            };
        }

        var result = (JsonObject)Detach(xref);
        result["available"] = true;
        var nameFilter = request.Text("nameFilter");
        var device = request.Text("device");
        var maxItems = (int)request.Number("maxItems", DefaultMaxItems, 1, 100000);
        var cursorText = request.Text("cursor");
        var truncated = false;
        var nextOffset = 0;
        if (result["references"] is JsonArray references)
        {
            var kept = references
                .OfType<JsonObject>()
                .Where(r => device == null || Same((string?)r["scope"], device))
                .Where(r => nameFilter == null || Contains((string?)r["user"], nameFilter) || Contains((string?)r["used"], nameFilter))
                .ToList();
            var offset = ReaderObjects.Cursor(cursorText, kept.Count);
            result["referencesTotal"] = references.Count;
            result["referencesMatched"] = kept.Count;
            result["references"] = new JsonArray(kept.Skip(offset).Take(maxItems).Select(r => (JsonNode)WithAccess((JsonObject)Detach(r))).ToArray());
            truncated |= kept.Count > offset + maxItems;
            nextOffset = Math.Max(nextOffset, offset + maxItems);
        }

        if (result["addresses"] is JsonArray addresses)
        {
            var kept = addresses
                .OfType<JsonObject>()
                .Where(a => device == null || Same((string?)a["scope"], device))
                .Where(a => nameFilter == null || Contains((string?)a["tag"], nameFilter))
                .ToList();
            var offset = ReaderObjects.Cursor(cursorText, kept.Count);
            result["addressesTotal"] = addresses.Count;
            result["addressesMatched"] = kept.Count;
            result["addresses"] = new JsonArray(kept.Skip(offset).Take(maxItems).Select(a => (JsonNode)Detach(a)).ToArray());
            truncated |= kept.Count > offset + maxItems;
            nextOffset = Math.Max(nextOffset, offset + maxItems);
        }

        result["truncated"] = truncated;
        if (truncated)
        {
            // One cursor pages references and addresses together.
            result["nextCursor"] = nextOffset.ToString(System.Globalization.CultureInfo.InvariantCulture);
        }
        return result;
    }

    /// <summary>
    /// Adds access (read, write, readWrite, call or instance) decoded from the raw XRef.db flags: bit 1 read, bit 2 write,
    /// bits 4 and 8 together a call, bit 16 an instance. Compared against the code of the using blocks; other values give null.
    /// </summary>
    internal static JsonObject WithAccess(JsonObject reference)
    {
        reference["access"] = AccessOf(reference["flags"] is JsonValue value && value.TryGetValue(out int flags) ? flags : (int?)null);
        return reference;
    }

    internal static string? AccessOf(int? flags)
    {
        switch (flags)
        {
            case 1: return "read";
            case 2: return "write";
            case 3: return "readWrite";
            case 12: return "call";
            case 16: return "instance";
            default: return null;
        }
    }

    /// <summary>Default number of list entries one call returns (xref references, search hits).</summary>
    internal const int DefaultMaxItems = 500;

    internal static bool Contains(string? text, string part)
    {
        return text != null && text.Contains(part, StringComparison.OrdinalIgnoreCase);
    }

    private static JsonNode ProgramInfo(TiaProject project, ReaderRequest request, CancellationToken cancellationToken)
    {
        var info = (JsonObject)Detach(project.GetProgramInfo(cancellationToken));
        var device = request.Text("device");
        if (device != null && info["plcs"] is JsonArray plcs)
        {
            var kept = plcs.OfType<JsonObject>()
                .Where(p => Same((string?)p["name"], device) || Same((string?)p["device"], device))
                .Select(p => (JsonNode)Detach(p))
                .ToArray();
            if (kept.Length == 0)
            {
                throw new ReaderNotFoundException(
                    "No PLC '" + device + "'. PLCs: " + Join(plcs.OfType<JsonObject>().Select(p => (string?)p["name"] ?? string.Empty)) + ".");
            }

            info["plcs"] = new JsonArray(kept);
        }

        return info;
    }

    /// <summary>Interfaces, access settings and OPC UA per PLC; the symbol list only with includeSymbols.</summary>
    private static JsonNode Communication(TiaProject project, ReaderRequest request, CancellationToken cancellationToken)
    {
        var info = project.GetCommunication(cancellationToken).ToJson();
        var device = request.Text("device");
        var includeSymbols = request.Flag("includeSymbols");
        if (!(info["plcs"] is JsonArray plcs))
        {
            return info;
        }

        var kept = new JsonArray();
        foreach (var plc in plcs.OfType<JsonObject>())
        {
            if (device != null && !Same((string?)plc["name"], device) && !Same((string?)plc["device"], device))
            {
                continue;
            }

            var node = (JsonObject)Detach(plc);
            if (!includeSymbols && node["symbols"] is JsonArray symbols)
            {
                node["symbolCount"] = symbols.Count;
                node.Remove("symbols");
            }

            kept.Add(node);
        }

        if (device != null && kept.Count == 0)
        {
            throw new ReaderNotFoundException(
                "No PLC '" + device + "'. PLCs: " + Join(plcs.OfType<JsonObject>().Select(p => (string?)p["name"] ?? string.Empty)) + ".");
        }

        var result = (JsonObject)Detach(info);
        result["plcs"] = kept;
        return result;
    }

    /// <summary>The kinds of the kinds argument of sources: block, dataType, tagTable; null when not given.</summary>
    private static HashSet<string>? SourceKinds(string? text)
    {
        if (text == null)
        {
            return null;
        }

        var allowed = new[] { "block", "dataType", "tagTable" };
        var entries = text.TrimStart().StartsWith('[')
            ? ((JsonNode.Parse(text) as JsonArray) ?? new JsonArray()).Select(n => n?.ToString() ?? string.Empty)
            : text.Split(',');
        var kinds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var entry in entries.Select(e => e.Trim()).Where(e => e.Length > 0))
        {
            kinds.Add(allowed.FirstOrDefault(a => string.Equals(a, entry, StringComparison.OrdinalIgnoreCase))
                ?? throw new ReaderArgumentException("Unknown kind '" + entry + "' for sources. Kinds: block, dataType, tagTable."));
        }

        if (kinds.Count == 0)
        {
            throw new ReaderArgumentException("kinds is empty. Kinds: block, dataType, tagTable.");
        }

        return kinds;
    }

    /// <summary>The kind argument value a source file belongs to.</summary>
    private static string SourceKind(string fileKind)
    {
        return fileKind == "TagTable" ? "tagTable" : fileKind == "UDT" ? "dataType" : "block";
    }

    /// <summary>
    /// targetPath with kinds: writes the selected sources in the folder layout of ExportSources
    /// (folder\PLC\Program blocks\group...\name.ext), UTF-8 with byte order mark.
    /// </summary>
    private static JsonObject WriteSources(TiaSourceSet set, string targetPath, string? device, HashSet<string> kinds)
    {
        var target = System.IO.Path.GetFullPath(targetPath);
        var written = new JsonArray();
        var encoding = new System.Text.UTF8Encoding(true);
        foreach (var file in set.Files.Where(f => (device == null || Same(f.Plc, device)) && kinds.Contains(SourceKind(f.Kind))))
        {
            var folder = System.IO.Path.Combine(
                new[] { target, SafeName(file.Plc) }
                    .Concat((file.Folder ?? string.Empty).Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries).Select(SafeName))
                    .ToArray());
            Directory.CreateDirectory(folder);
            var path = System.IO.Path.Combine(folder, SafeName(file.Name) + file.Extension);
            File.WriteAllText(path, file.Content, encoding);
            var item = DescribeSource(file);
            item["file"] = path;
            written.Add(item);
        }

        return new JsonObject
        {
            ["targetPath"] = target,
            ["count"] = written.Count,
            ["items"] = written,
            ["skipped"] = DescribeSkipped(set.Skipped.Where(s => device == null || Same(s.Plc, device)).ToList())
        };
    }

    private static string SafeName(string name)
    {
        var invalid = System.IO.Path.GetInvalidFileNameChars();
        return new string(name.Select(c => invalid.Contains(c) ? '_' : c).ToArray());
    }

    /// <summary>
    /// Sources of blocks, PLC data types and tag tables: the list, the text of the sources named <c>name</c>, or all
    /// of them written to <c>targetPath</c>.
    /// </summary>
    private static JsonNode Sources(TiaProject project, ReaderRequest request, CancellationToken cancellationToken)
    {
        var targetPath = request.Text("targetPath");
        var name = request.Text("name");
        var device = request.Text("device");
        var kinds = SourceKinds(request.Text("kinds"));
        if (targetPath != null && kinds != null)
        {
            if (name != null)
            {
                throw new ReaderArgumentException("targetPath writes all sources of the selected kinds; do not combine it with name.");
            }

            return WriteSources(project.GetSources(cancellationToken), targetPath, device, kinds);
        }

        if (targetPath != null)
        {
            if (name != null || device != null)
            {
                throw new ReaderArgumentException("targetPath writes all sources; do not combine it with name or device (use kinds to narrow it).");
            }

            var export = project.ExportSources(targetPath, cancellationToken);
            var written = new JsonArray();
            for (var i = 0; i < export.Sources.Count; i++)
            {
                var item = DescribeSource(export.Sources[i]);
                item["file"] = export.Paths[i];
                written.Add(item);
            }

            return new JsonObject
            {
                ["targetPath"] = export.Folder,
                ["count"] = export.Sources.Count,
                ["items"] = written,
                ["skipped"] = DescribeSkipped(export.Skipped)
            };
        }

        var set = project.GetSources(cancellationToken);
        var files = set.Files
            .Where(f => device == null || Same(f.Plc, device))
            .Where(f => kinds == null || kinds.Contains(SourceKind(f.Kind)))
            .ToList();
        if (name != null)
        {
            var names = NameSelector.Parse(name);
            var matches = files.Where(f => names.Matches(f.Name)).ToList();
            if (matches.Count == 0)
            {
                throw new ReaderNotFoundException("No source '" + names.Text + "'. Available: " + Join(files.Select(f => f.Name)) + ".");
            }

            return new JsonObject
            {
                ["count"] = matches.Count,
                ["items"] = new JsonArray(matches.Select(f =>
                {
                    var item = DescribeSource(f);
                    item["content"] = f.Content;
                    return (JsonNode)item;
                }).ToArray())
            };
        }

        return new JsonObject
        {
            ["count"] = files.Count,
            ["items"] = new JsonArray(files.Select(f => (JsonNode)DescribeSource(f)).ToArray()),
            ["skipped"] = DescribeSkipped(set.Skipped.Where(s => device == null || Same(s.Plc, device)).ToList())
        };
    }

    private static JsonObject DescribeSource(TiaSourceFile file)
    {
        var item = new JsonObject
        {
            ["plc"] = file.Plc,
            ["folder"] = file.Folder,
            ["name"] = file.Name,
            ["extension"] = file.Extension,
            ["kind"] = file.Kind,
            ["language"] = file.Language,
            ["chars"] = file.Content.Length
        };
        if (file.Notes.Count > 0)
        {
            item["notes"] = new JsonArray(file.Notes.Select(n => (JsonNode)n).ToArray());
        }

        return item;
    }

    private static JsonArray DescribeSkipped(IReadOnlyList<SkippedSource> skipped)
    {
        return new JsonArray(skipped.Select(s => (JsonNode)new JsonObject
        {
            ["plc"] = s.Plc,
            ["folder"] = s.Folder,
            ["name"] = s.Name,
            ["reason"] = s.Reason
        }).ToArray());
    }
}
