// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Registry partial: TiaPlcSoftware object level edits (tags, user constants, block create, attributes, protection,
    /// compare, checksums, fingerprints, SIMATIC SD documents, software units) and the watchTable / technologyObject families.
    /// </summary>
    public static partial class McpToolRegistry
    {
        private const string PTagTableName = "Tag table name (searched recursively below groupPath); default: the default tag table.";

        private static IEnumerable<McpToolOperation> BuildPlcEditOperations()
        {
            const string block = "tia.project.plc.block.";
            const string tagTable = "tia.project.plc.tag_table.";

            yield return KindOp(
                "create", "tagTable", tagTable + "create", "create tag table",
                "Create an empty PLC tag table via PlcTagTableComposition.Create(name) in the folder groupPath. Add tags with "
                + "TiaPlcSoftware(tagCreate). Returns: created, name, groupPath.",
                Req("name"),
                new[] { Param("path", PProject), Param("device", PPlcDevice), Param("name", "New tag table name."), Param("groupPath", PGroupPath) });

            foreach (var member in new[] { "tag", "constant" })
            {
                var isTag = member == "tag";
                var nameKey = isTag ? "tagName" : "constantName";
                var valueKey = isTag ? "logicalAddress" : "value";
                var label = isTag ? "PLC tag" : "user constant";
                var segment = isTag ? "tag." : "constant.";
                var listKey = isTag ? "tags" : "constants";
                yield return KindOp(
                    member + "Create", "tagTable", tagTable + segment + "create", "create " + label,
                    "Create one " + label + " in a tag table via " + (isTag ? "PlcTagComposition" : "PlcUserConstantComposition")
                    + ".Create(name, dataTypeName, " + (isTag ? "logicalAddress" : "value") + ") and optionally set its comment, "
                    + "or many in one call with " + listKey + " (JSON array of objects with " + nameKey + ", dataType, " + valueKey
                    + ", optional comment, e.g. [{\"" + nameKey + "\":\"" + (isTag ? "PumpOn\",\"dataType\":\"Bool\",\"logicalAddress\":\"%Q0.0" : "MaxLevel\",\"dataType\":\"Int\",\"value\":\"95")
                    + "\"}]). " + (isTag ? "logicalAddress in TIA notation, e.g. %I0.0, %Q4.1, %MW10, %MD20; I/O addresses are checked against "
                        + "the modules of the CPU and a notice names an address no module owns or a word between two channels "
                        + "(channel addresses: TiaDeviceItem(addressList) tagAddresses). " : "value as TIA literal, e.g. 1500 or 16#FF. ")
                    + "Names are unique across all tag tables of the PLC. Returns: created, table, item; with " + listKey
                    + ": created (count), items[], failed[] (name, error), partial.",
                    Req(),
                    new[]
                    {
                        Param("path", PProject),
                        Param("device", PPlcDevice),
                        Param("name", PTagTableName),
                        Param("groupPath", PGroupPath),
                        Param(nameKey, "Name of the new " + label + "; required unless " + listKey + " is set."),
                        Param("dataType", "Data type name, e.g. Bool, Int, Real, \"UDT_Name\"; required with " + nameKey + "."),
                        Param(valueKey, (isTag ? "Logical address, e.g. %M10.0" : "Constant value") + "; required with " + nameKey + "."),
                        Param("comment", "Optional comment text."),
                        Param("culture", "Optional project language for comment; default: project editing language."),
                        Param(listKey, "Optional JSON array of " + label + "s to create in one call instead of " + nameKey
                            + " (at most " + McpBulkArguments.MaxItems + "); each entry is reported on its own, created entries stay.")
                    });

                var setParameters = new List<McpToolParameter>
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", PTagTableName),
                    Param("groupPath", PGroupPath),
                    Param(nameKey, "Current name of the " + label + "."),
                    Param("newName", "Optional new name."),
                    Param("dataType", "Optional new data type name."),
                    Param(valueKey, isTag ? "Optional new logical address." : "Optional new value."),
                    Param("comment", "Optional new comment (empty string clears it)."),
                    Param("culture", "Optional project language for comment; default: project editing language.")
                };
                if (isTag)
                {
                    setParameters.Add(Param("externalAccessible", "Optional true/false: accessible from HMI/OPC UA."));
                    setParameters.Add(Param("externalVisible", "Optional true/false: visible in HMI engineering."));
                    setParameters.Add(Param("externalWritable", "Optional true/false: writable from HMI/OPC UA."));
                }

                yield return KindOp(
                    member + "Set", "tagTable", tagTable + segment + "set", "change " + label,
                    "Change name, data type, " + (isTag ? "logical address, comment and external access flags" : "value and comment")
                    + " of one " + label + " through its Openness properties; only given fields change. Returns: changed, before, after.",
                    Req(nameKey),
                    setParameters.ToArray());

                yield return KindOp(
                    member + "Delete", "tagTable", tagTable + segment + "delete", "delete " + label,
                    "Delete one " + label + " of a tag table via " + (isTag ? "PlcTag" : "PlcUserConstant") + ".Delete(). Code that "
                    + "uses it becomes inconsistent until compiled again. Returns: deleted, item.",
                    Req(nameKey),
                    new[] { Param("path", PProject), Param("device", PPlcDevice), Param("name", PTagTableName), Param("groupPath", PGroupPath), Param(nameKey, "Name of the " + label + " to delete.") },
                    destructive: true);
            }

            yield return KindOp(
                "systemConstantList", "tagTable", tagTable + "system_constant.list", "list system constants",
                "List the system constants (hardware identifiers, OB and event numbers) of all tag tables; read only in Openness. "
                + "Returns: count, items[].name, dataType, value, table.",
                Req(),
                new[] { Param("path", PProject), Param("device", PPlcDevice), Param("nameFilter", PNameFilter) });

            yield return KindOp(
                "create", "block", block + "create", "create instance DB",
                "Create an instance DB of an existing FB via PlcBlockComposition.CreateInstanceDB(name, autoNumber, number, "
                + "instanceOf), or a ProDiag FB via CreateFB (Openness V21 accepts only programmingLanguage ProDiag there). Create "
                + "FC, FB, OB and global DB in SCL, LAD or FBD with TiaPlcSoftware(documentWrite). Returns: created, name, "
                + "blockType, number.",
                Req("name", "blockType"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "New block name."),
                    Param("groupPath", PGroupPath),
                    Param("blockType", "FB or InstanceDB."),
                    Param("number", "Optional block number; omit for automatic numbering."),
                    Param("programmingLanguage", "FB only: ProDiag (default and the only value Openness V21 accepts; other languages via documentWrite)."),
                    Param("instanceOf", "InstanceDB only: name of the FB, or an IEC timer or counter instruction (e.g. TON_TIME, CTU_INT, IEC_TIMER), whose DB is generated from a DB source.")
                });

            yield return KindOp(
                "memoryList", "block", block + "memory_list", "load and work memory of blocks",
                "Load and work memory in bytes of every block (or of names / below groupPath) in one call, read from "
                + "PlcBlock.LoadMemoryLength and WorkMemoryLength, with totals per block type (OB, FB, FC, DB) like the program "
                + "information of TIA Portal. System blocks (e.g. PID_Compact, from PlcBlockSystemGroup.SystemBlockGroups) are "
                + "included unless includeSystemBlocks is false or groupPath is set. A block without lengths gets unavailable "
                + "(NOT_CONSISTENT: compile first; KNOW_HOW_PROTECTED) and is left out of the totals. Openness offers no API for "
                + "the Resources tab (totals against the CPU limits, retain, I/O) or the assignment list. Returns: totals[], "
                + "loadMemory, workMemory, items[] (name, blockType, number, system, loadMemory, workMemory, unavailable).",
                Req(),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("names", PNames),
                    Param("groupPath", PGroupPath),
                    Param("nameFilter", PNameFilter),
                    Param("includeSystemBlocks", "Optional; default true: also the system blocks (only without groupPath).")
                });

            foreach (var kind in new[] { "block", "type", "tagTable", "watchTable", "technologyObject" })
            {
                var prefix = "tia.project.plc." + BridgeSegmentFor(kind) + ".";
                yield return KindOp(
                    "attributeGet", kind, prefix + "attribute.get", "read Openness attributes",
                    "Read every Openness attribute of one object via GetAttributeInfos and GetAttribute (e.g. Number, AutoNumber, "
                    + "MemoryLayout, HeaderAuthor, HeaderVersion, timestamps, memory lengths; memory of all blocks at once: "
                    + "TiaPlcSoftware(memoryList, block)). Returns: attributes, writable.",
                    Req("name"),
                    new[] { Param("path", PProject), Param("device", PPlcDevice), Param("name", "Object name; searched recursively below groupPath."), Param("groupPath", PGroupPath) });

                yield return KindOp(
                    "attributeSet", kind, prefix + "attribute.set", "set Openness attributes",
                    "Set Openness attributes of one object from a JSON object, e.g. {\"AutoNumber\": false, \"Number\": 20, "
                    + "\"HeaderAuthor\": \"me\", \"MemoryLayout\": \"Standard\"}; values are converted to the attribute type (enum "
                    + "names, bool, numbers). All values go in one transaction via SetAttributes (all or nothing) where Openness "
                    + "offers it, otherwise one by one; AutoNumber is always applied before Number. TiaPlcSoftware(attributeGet) "
                    + "lists the writable ones. Returns: setCount, atomic, results[].status.",
                    Req("name", "attributes"),
                    new[]
                    {
                        Param("path", PProject),
                        Param("device", PPlcDevice),
                        Param("name", "Object name; searched recursively below groupPath."),
                        Param("groupPath", PGroupPath),
                        Param("attributes", "JSON object of attribute name to new value.")
                    });
            }

            foreach (var kind in new[] { "block", "type", "tagTable" })
            {
                var prefix = "tia.project.plc." + BridgeSegmentFor(kind) + ".";
                var tags = kind == "tagTable";
                var parameters = new List<McpToolParameter>
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", tags
                        ? "Optional tag table name; default all tag tables."
                        : "Optional block or PLC data type name; omit to check every object below groupPath."),
                    Param("groupPath", PGroupPath)
                };
                if (tags)
                {
                    parameters.Add(Param("tagName", "Optional PLC tag; omit to check every tag of the tag table(s)."));
                    parameters.Add(Param(
                        "tagNames",
                        "Optional list of PLC tags (JSON array or comma separated): the full tree of each in one call, "
                        + "as tags[] with missing[] for names without a tag."));
                }

                parameters.Add(Param("filter", PCrossReferenceFilter));
                parameters.Add(Param(
                    "withPartners",
                    "Optional; true adds to each summarized item the names of its partners: usedBy[] (objects using it) and uses[] "
                    + "(objects it uses), like the dependency structure of TIA Portal."));
                parameters.Add(Param("nameFilter", "Optional case-insensitive substring filter on the object name (check of several objects)."));
                yield return KindOp(
                    "crossReferenceList", kind, prefix + "cross_reference_list", "list cross references",
                    "List where " + (tags ? "a PLC tag" : "a block or PLC data type") + " is used, via "
                    + "GetService<CrossReferenceService>().GetCrossReferences(filter): program code, HMI tags and screens, "
                    + "technology objects, hardware. With " + (tags ? "tagName" : "name") + " the full tree is returned: "
                    + "items[] (name, typeName, address, path, references[] with locations[]: name, access, address, "
                    + "referenceLocation, referenceType)" + (tags ? "; tagNames: that tree for several tags (tags[])" : string.Empty)
                    + ". Without it every " + (tags ? "tag of the tag table(s)" : "object")
                    + " is checked and summarized, e.g. filter unused lists objects that are unused or have unused members: "
                    + "items[] (name, typeName, usedByCount, usesCount, otherReferenceCounts, memberCount); usedByCount and "
                    + "usesCount count referenceType UsedBy and Uses only, otherReferenceCounts the other types (e.g. "
                    + "TypeInstance, OverlapsWith); usedByCount 0 means nothing references it."
                    + " Openness does not cover user constants. Long runs return jobId "
                    + "(TiaJob). Returns: filter, count, items[].",
                    Req(),
                    parameters.ToArray(),
                    readOnly: true);
            }

            foreach (var kind in new[] { "block", "type" })
            {
                var prefix = "tia.project.plc." + kind + ".";
                yield return KindOp(
                    "fingerprintGet", kind, prefix + "fingerprint.get", "read fingerprints",
                    "Read the fingerprints of blocks or PLC data types via FingerprintProvider.GetFingerprints() (hashes per Code, "
                    + "Interface, Comments, Texts, Properties ...) to detect changes without export. Returns: items[].fingerprints.",
                    Req(),
                    new[] { Param("path", PProject), Param("device", PPlcDevice), Param("name", "Object name."), Param("names", PNames), Param("groupPath", PGroupPath) },
                    readOnly: true);

                yield return KindOp(
                    "documentExport", kind, prefix + "document.export", "export SIMATIC SD documents",
                    "Export objects as SIMATIC SD documents (YAML based, e.g. .s7dcl / .s7res) via ExportAsDocuments(DirectoryInfo, "
                    + "name). Openness supports this for SCL, LAD and FBD blocks and PLC data types. Returns: targetDirectory, "
                    + "items[].files, items[].messages.",
                    Req(),
                    new[]
                    {
                        Param("path", PProject),
                        Param("device", PPlcDevice),
                        Param("name", "Optional single object name."),
                        Param("names", PNames),
                        Param("groupPath", PGroupPath),
                        Param("nameFilter", PNameFilter),
                        Param("recursive", PRecursive),
                        Param("targetPath", "Optional target directory; default %TEMP%\\TiaMcpXE\\exports\\tia<TIA process id>\\<project>\\<device>\\documents."),
                        Param("summaryOnly", PSummaryOnly)
                    },
                    readOnly: true);

                yield return KindOp(
                    "documentGet", kind, prefix + "document.get", "read SIMATIC SD text",
                    "Read one " + (kind == "block" ? "block" : "PLC data type") + " as SIMATIC SD text: source (.s7dcl: attributes, "
                    + "interface, networks; LAD and FBD as RUNG text, SCL as code) and resources (.s7res: multilingual texts). "
                    + "Edit the text and write it back with TiaPlcSoftware(documentWrite). Returns: source, resources.",
                    Req("name"),
                    new[] { Param("path", PProject), Param("device", PPlcDevice), Param("name", "Object name; searched recursively below groupPath."), Param("groupPath", PGroupPath) });

                yield return KindOp(
                    "documentWrite", kind, prefix + "document.write", "create or replace from SD text",
                    "Create or replace one " + (kind == "block" ? "block (FC, FB, OB, DB in SCL, LAD or FBD)" : "PLC data type")
                    + " from SIMATIC SD text via ImportFromDocuments (Override). The name comes from the declaration line, e.g. "
                    + "FUNCTION \"FC_x\" : Void; an existing object keeps its folder unless groupPath is given. TIA validates the "
                    + "text and reports errors with line numbers. Start from TiaPlcSoftware(documentGet) of a similar object. "
                    + "Some LAD/FBD boxes have other names in SD than in TIA (NORM_X is Normalize, SCALE_X is Scale, each with an "
                    + "S7_Templates pragma; see the guide). "
                    + (kind == "block"
                        ? "SD is not classic SCL (no VERSION, BEGIN or S7_Optimized_Block; DB syntax in the guide); classic "
                            + ".scl files with FBs or FCs go through TiaPlcSoftware(sourceImport). "
                        : string.Empty)
                    + "Classic SCL DBs and UDTs are rewritten to SD first (normalized, normalizedSource). "
                    + "Long sources: pass sourceFile (a .s7dcl file). Returns: created, replaced, removedMembers, partialImport, compile.",
                    Req(),
                    new[]
                    {
                        Param("path", PProject),
                        Param("device", PPlcDevice),
                        Param("source", "SIMATIC SD source text (.s7dcl content); required unless sourceFile is set."),
                        Param("sourceFile", "Alternative to source: absolute path of a .s7dcl file; a .s7res file of the same name next to it supplies resources."),
                        Param("resources", "Optional .s7res text with the MultiLingualTexts the source references (S7_MLC ids)."),
                        Param("groupPath", PGroupPath + " Target folder for a new object."),
                        Param("compileAfter", "Optional; default true compiles the block after the import.")
                    },
                    destructive: true);

                yield return KindOp(
                    "documentImport", kind, prefix + "document.import", "import SIMATIC SD documents",
                    "Import one object from SIMATIC SD documents via ImportFromDocuments(DirectoryInfo, name, ImportDocumentOptions) "
                    + "into the folder groupPath. Returns: state, imported, messages.",
                    Req("sourcePath", "name"),
                    new[]
                    {
                        Param("path", PProject),
                        Param("device", PPlcDevice),
                        Param("sourcePath", "Directory that holds the documents (from documentExport)."),
                        Param("name", "Document base name, usually the object name."),
                        Param("groupPath", PGroupPath),
                        Param("importMode", "Optional ImportDocumentOptions: Override (default), None, SkipInactiveCultures, ActivateInactiveCultures.")
                    },
                    destructive: true);
            }

            yield return KindOp(
                "networkGet", "block", block + "network.get", "read networks as SD text",
                "Read the networks of one block (SCL, LAD, FBD) as SIMATIC SD code with language, title and comment per network, "
                + "plus the declaration (interface). LAD example: RUNG wire#powerrail / Contact( #a ) / I_Contact( #b ) / Coil( #q ) "
                + "/ END_RUNG; FBD: RUNG #a / A( in2 := NOT #b ) / Coil( #q ) / END_RUNG; boxes Move( in := #x, out1 => #y ). "
                + "Use this text as template for TiaPlcSoftware(networkWrite). Returns: networkCount, declaration, networks[].code.",
                Req("name"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "Block name."),
                    Param("groupPath", PGroupPath),
                    Param("network", "Optional 1-based network number to return only that network.")
                });

            yield return KindOp(
                "networkWrite", "block", block + "network.write", "write networks as SD text",
                "Append, insert, replace or delete networks of one block in SIMATIC SD syntax (LAD, FBD or SCL per network): the "
                + "block is exported as SD document, the networks are changed, and the document is imported again (Override) and "
                + "compiled; interface and other networks stay unchanged. TIA rejects invalid code with line numbers. LAD "
                + "parallel branches: one RUNG per branch, joined with wire#w1 (see networkGet output). Returns: networksBefore, replacedNetworks (index, oldTitle), "
                + "networksAfter, importMessages, compile.",
                Req("name"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "Block name."),
                    Param("groupPath", PGroupPath),
                    Param("mode", "append (default), insert, replace, replaceAll, or delete. An SCL block has one network: use replace, index 1, with the whole code."),
                    Param("index", "1-based network for insert, replace and delete; replace overwrites as many consecutive networks as networks has, starting here (use insert for additional ones)."),
                    Param("count", "delete only: number of networks; default 1."),
                    Param("networks", "JSON array of {code, language (LAD | FBD | SCL; default: block language), title, comment}; "
                        + "title / comment as text (culture) or {\"en-US\": \"...\"}. code is the network body, e.g. "
                        + "\"RUNG wire#powerrail\\nContact( #a )\\nCoil( #q )\\nEND_RUNG\"."),
                    Param("culture", "Optional language for plain title / comment strings; default: project editing language."),
                    Param("compileAfter", "Optional; default true compiles the block after the import."),
                    Param("keepOnError", "Optional true keeps the change when the compile reports errors or the import ends with PartialSuccess; default false restores the previous block.")
                },
                destructive: true);

            yield return KindOp(
                "protection", "block", block + "protection", "know-how or write protect",
                "Know-how protection via PlcBlockProtectionProvider (action protect / unprotect) or write protection via "
                + "PlcBlockWriteProtectionProvider (writeDefine, writeProtect, writeUnprotect, writeChange: Change(password, "
                + "newPassword); without newPassword it removes the write protection password). Export and get of a know-how "
                + "protected block return only its public interface until it is unprotected. Returns: isKnowHowProtected, "
                + "writeProtected, writeProtectionRemoved.",
                Req("name", "action", "password"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "Block name."),
                    Param("groupPath", PGroupPath),
                    Param("action", "protect, unprotect, writeDefine, writeProtect, writeUnprotect, or writeChange."),
                    Param("password", "Protection password."),
                    Param("newPassword", "writeChange only: new password; omit it to remove the write protection password.")
                },
                destructive: true);

            yield return KindOp(
                "compare", "block", block + "compare", "compare PLC software",
                "Compare the PLC software with another PLC of the project (PlcSoftware.CompareTo, targetDevice) or with the "
                + "connected CPU (CompareToOnline, online true; needs an online connection). Returns only differing elements by "
                + "default. Returns: rootState, differenceCount, elements[].path, state.",
                Req(),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("targetDevice", "Other PLC to compare with (offline/offline)."),
                    Param("online", "Optional true compares with the online CPU instead."),
                    Param("includeIdentical", "Optional true also lists identical elements."),
                    Param("maxDepth", "Optional tree depth; default 8, max 30.")
                },
                readOnly: true);

            yield return KindOp(
                "checksumGet", "block", block + "checksum.get", "read program checksums",
                "Read the software and text list checksums of the compiled PLC program via PlcChecksumProvider. Returns: software, textLists.",
                Req(),
                new[] { Param("path", PProject), Param("device", PPlcDevice) });

            yield return KindOp(
                "memberGet", "block", block + "member.get", "read DB members",
                "Read the members of one data block without export via DataBlock.Interface.Members and Member.GetAttribute: "
                + "every member with its path, dataTypeName, startValue, retain, externalAccessible, externalVisible, "
                + "externalWritable, setpoint and the other attributes Openness reports (e.g. snapshot, defaultValue). member "
                + "limits the result to one member and its nested members (structs, UDTs, array elements, e.g. Recipe or Recipe.data[0]). Only data blocks "
                + "(global, instance, array DB) expose members. Returns: name, count, truncated, members[].path.",
                Req("name"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "Data block name; searched recursively below groupPath."),
                    Param("groupPath", PGroupPath),
                    Param("member", "Optional member path, dotted with array indexes, e.g. Recipe.data[0].speed; default all members."),
                    Param("maxDepth", "Optional nesting depth; default 8, max 30.")
                });

            yield return KindOp(
                "memberSet", "block", block + "member.set", "set DB member values",
                "Set start values and member attributes of one data block in place via Member.SetAttribute (the DB keeps its "
                + "identity, unlike documentWrite). members is a JSON object of member path to the new StartValue, or to an "
                + "object of attributes: StartValue, Retain, ExternalAccessible, ExternalVisible, ExternalWritable, Setpoint (Retain only on top-level members of optimized DBs), "
                + "e.g. {\"Recipe.speed\": \"12.5\", \"Recipe.name\": \"'Water'\", \"Recipe.mode\": {\"StartValue\": \"2\", "
                + "\"Retain\": true}}. String start values keep their quotes. Each attribute is reported on its own; compile "
                + "afterwards. Returns: setCount, errorCount, results[] (member, attribute, status, before, after).",
                Req("name", "members"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "Data block name; searched recursively below groupPath."),
                    Param("groupPath", PGroupPath),
                    Param("members", "JSON object of member path to StartValue or to {attribute: value} (at most " + McpBulkArguments.MaxItems + " paths).")
                });

            yield return KindOp(
                "unitList", "block", block + "unit.list", "list software units",
                "List the software units (PlcUnitProvider.UnitGroup: Units and SafetyUnits) with relations. "
                + "Returns: count, items[].name, items[].relations[].relatedObject, items[].relations[].relationType.",
                Req(),
                new[] { Param("path", PProject), Param("device", PPlcDevice) });

            yield return KindOp(
                "unitCreate", "block", block + "unit.create", "create software unit",
                "Create a software unit via PlcUnitComposition.Create(name). Returns: created, name.",
                Req("name"),
                new[] { Param("path", PProject), Param("device", PPlcDevice), Param("name", "Software unit name.") });

            yield return KindOp(
                "unitSet", "block", block + "unit.set", "change software unit",
                "Change name, author, comment or namespace preset of a software unit or the safety unit; only given values change. The "
                + "content of a unit: the block, type and tagTable operations with unit. Publish a block or type to other units: "
                + "attributeSet with unit and {\"Access\":\"Published\"}; its namespace: {\"Namespace\":\"...\"}. Returns: changed, before, after.",
                Req("name"),
                new[]
                {
                    Param("path", PProject), Param("device", PPlcDevice), Param("name", "Software unit name."),
                    Param("newName", "Optional new name."), Param("author", "Optional author."),
                    Param("comment", "Optional comment (empty string clears it)."),
                    Param("culture", "Optional project language for comment; default: project editing language."),
                    Param("namespacePreset", "Optional namespace for new objects of the unit, e.g. Plant.Motors.")
                });

            yield return KindOp(
                "unitDelete", "block", block + "unit.delete", "delete software unit",
                "Delete a software unit with its blocks, tags and types via PlcUnit.Delete(). Returns: deleted.",
                Req("name"),
                new[] { Param("path", PProject), Param("device", PPlcDevice), Param("name", "Software unit name.") },
                destructive: true);

            foreach (var op in BuildPlcGenericFamilyOperations("watchTable", "watch table", "watch and force table folder", "PlcWatchTable"))
            {
                yield return op;
            }

            yield return KindOp(
                "create", "watchTable", "tia.project.plc.watch_table.create", "create watch table",
                "Create an empty watch table via PlcWatchTableComposition.Create(name). Returns: created, name.",
                Req("name"),
                new[] { Param("path", PProject), Param("device", PPlcDevice), Param("name", "New watch table name."), Param("groupPath", PGroupPath) });

            yield return KindOp(
                "get", "watchTable", "tia.project.plc.watch_table.get", "read table entries",
                "Read the entries of one watch table, or of a force table of the same name (Name, Address, DisplayFormat, "
                + "MonitorTrigger, ModifyValue, ModifyIntention, ForceValue ...). Returns: tableType, entryCount, entries[].",
                Req("name"),
                new[] { Param("path", PProject), Param("device", PPlcDevice), Param("name", "Watch or force table name."), Param("groupPath", PGroupPath) });

            yield return KindOp(
                "entryAdd", "watchTable", "tia.project.plc.watch_table.entry.add", "add table entry",
                "Append one entry to a watch or force table, e.g. {\"Name\": \"\\\"DB_Integers\\\".Int_write\", \"DisplayFormat\": "
                + "\"DEC_signed\", \"ModifyValue\": \"5\"} or a comment row {\"Comment\": \"text\"}. Openness entries have no writable "
                + "attributes, so the table goes through a SimaticML round trip (export, add entry, import Override); Address, "
                + "ModifyIntention and ForceIntention are read-only. Returns: added, index, entry.",
                Req("name", "entry"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "Watch or force table name."),
                    Param("groupPath", PGroupPath),
                    Param("entry", "JSON object: Name (symbol or address, e.g. \"\\\"Tag\\\"\" or %MW10), DisplayFormat, MonitorTrigger, ModifyTrigger, ModifyValue, ForceValue; or Comment alone for a comment row.")
                });

            yield return KindOp(
                "entryDelete", "watchTable", "tia.project.plc.watch_table.entry.delete", "delete table entry",
                "Delete one entry of a watch or force table by 1-based index or by name / address (SimaticML round trip, as "
                + "entries cannot be deleted through the API). Returns: deleted, entry.",
                Req("name"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "Watch or force table name."),
                    Param("groupPath", PGroupPath),
                    Param("index", "1-based entry index from get."),
                    Param("entryName", "Alternative to index: entry name or address.")
                },
                destructive: true);

            foreach (var op in BuildPlcGenericFamilyOperations("technologyObject", "technology object", "technology object folder", "TechnologicalInstanceDB"))
            {
                yield return op;
            }

            yield return KindOp(
                "create", "technologyObject", "tia.project.plc.technology_object.create", "create technology object",
                "Create a technology object via TechnologicalInstanceDBComposition.Create(name, type, version), e.g. toType "
                + "TO_PositioningAxis, TO_SpeedAxis, TO_ExternalEncoder, PID_Compact, High_Speed_Counter with toVersion such as 9.0 "
                + "(the versions installed with TIA). A version TIA cannot create is INVALID_ARGUMENT listing the versions it can "
                + "create on this PLC (found by trying). Returns: created, name, number, toType, toVersion.",
                Req("name", "toType", "toVersion"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "New technology object name."),
                    Param("groupPath", PGroupPath),
                    Param("toType", "System library element, e.g. TO_PositioningAxis."),
                    Param("toVersion", "Version, e.g. 9.0.")
                });

            yield return KindOp(
                "get", "technologyObject", "tia.project.plc.technology_object.get", "read TO parameters",
                "Read a technology object with its TechnologicalParameter names and values (filter with parameterFilter; there are "
                + "often thousands). Returns: toType, toVersion, parameterCount, parameters[].name, value.",
                Req("name"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "Technology object name."),
                    Param("groupPath", PGroupPath),
                    Param("parameterFilter", "Optional case-insensitive substring on the parameter name, e.g. Actor."),
                    Param("maxParameters", "Optional maximum returned parameters; default 500.")
                });

            yield return KindOp(
                "parameterSet", "technologyObject", "tia.project.plc.technology_object.parameter.set", "set TO parameters",
                "Set TechnologicalParameter.Value of a technology object from a JSON object, e.g. {\"Actor.Type\": 1, "
                + "\"Units.LengthUnit\": 1013}; values are converted to the current value type. Returns: results[].status, before, after.",
                Req("name", "parameters"),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "Technology object name."),
                    Param("groupPath", PGroupPath),
                    Param("parameters", "JSON object of parameter name to new value.")
                });

            var toSelector = new[]
            {
                Param("path", PProject),
                Param("device", PPlcDevice),
                Param("name", "Technology object name."),
                Param("groupPath", PGroupPath)
            };
            const string PHardwareInterface =
                "Optional interface from hardwareConnectionGet: actor, sensor0-sensor3, torque (telegram 750), encoder, outputCam, "
                + "measuringInput; default the first one offered (actor for axes).";

            yield return KindOp(
                "hardwareConnectionGet", "technologyObject", "tia.project.plc.technology_object.hardware_connection.get",
                "read TO hardware connections",
                "List the hardware connection interfaces of an S7-1500 technology object (AxisHardwareConnectionProvider: "
                + "ActorInterface, SensorInterface[0..3], TorqueInterface; EncoderHardwareConnectionProvider; "
                + "OutputCamHardwareConnectionProvider; MeasuringInputHardwareConnectionProvider) with their state: "
                + "isConnected, inputOutputModule, inputModule, outputModule, inputAddress, outputAddress, connectOption, "
                + "channel, pathToDBMember, outputTag, sensorIndexInActorTelegram. Returns: interfaces[].",
                Req("name"),
                toSelector);

            yield return KindOp(
                "hardwareConnect", "technologyObject", "tia.project.plc.technology_object.hardware_connection.connect",
                "connect TO to hardware",
                "Connect one interface of a technology object to hardware, e.g. an axis to its drive telegram so the TO "
                + "compiles. Pass one target: deviceItem (module with input and output addresses, e.g. the telegram "
                + "submodule of a drive; with channelIndex a channel of a technology module), inputDeviceItem + "
                + "outputDeviceItem, inputAddress + outputAddress (bit addresses = byte address * 8, needed for Startdrive "
                + "drives), address (output cam, measuring input), dbMember (data block tag) or plcTag (analog drive: Actor.Type 0 first; output "
                + "cam). A sensor interface of the actor telegram and telegram 750 follow automatically. Modules of another "
                + "station (the drive) need targetDevice. S7-1200 axes connect through parameterSet (Actor.Type, "
                + "_Actor.Interface.PTO). Returns: connected, interface, overload, state.",
                Req("name"),
                toSelector.Concat(new[]
                {
                    Param("interface", PHardwareInterface),
                    Param("targetDevice", "Optional station that holds the module, e.g. the drive; default the PLC station."),
                    Param("deviceItem", "Module path in targetDevice as in TiaDevice(getDetails), e.g. Drive_1/Telegram 105."),
                    Param("channelIndex", "Optional channel number on deviceItem (technology modules such as TM Timer DIDQ): the channel index of Connect(DeviceItem, channelIndex) for measuring inputs, else the Number of the input (measuring input) or output (output cam) channel."),
                    Param("inputDeviceItem", "Module with the input addresses when input and output sit on separate modules."),
                    Param("outputDeviceItem", "Module with the output addresses; used with inputDeviceItem."),
                    Param("inputAddress", "Input bit address (integer as string, byte address * 8); used with outputAddress."),
                    Param("outputAddress", "Output bit address (integer as string, byte address * 8)."),
                    Param("address", "Bit address for an output cam or measuring input (integer as string)."),
                    Param("dbMember", "Data block tag path, e.g. \"DriveData\".Axis1; the DB must exist."),
                    Param("plcTag", "PLC tag name (analog drive output, output cam)."),
                    Param("connectOption", "Optional ConnectOption: Default or AllowAllModules (modules TIA does not recognize as standard telegram).")
                }).ToArray());

            yield return KindOp(
                "hardwareDisconnect", "technologyObject", "tia.project.plc.technology_object.hardware_connection.disconnect",
                "disconnect TO from hardware",
                "Disconnect one hardware connection interface of a technology object via Disconnect(). Returns: disconnected, "
                + "interface, state.",
                Req("name"),
                toSelector.Concat(new[] { Param("interface", PHardwareInterface) }).ToArray(),
                destructive: true);
        }

        private static IEnumerable<McpToolOperation> BuildPlcGenericFamilyOperations(string kind, string label, string folderLabel, string opennessType)
        {
            var prefix = "tia.project.plc." + BridgeSegmentFor(kind) + ".";
            yield return KindOp(
                "list", kind, prefix + "list", "enumerate objects",
                "List " + label + "s of a device's PlcSoftware recursively including folders. Returns: name, groupPath, objectType.",
                Req(),
                new[] { Param("path", PProject), Param("device", PPlcDevice), Param("groupPath", PGroupPath), Param("nameFilter", PNameFilter) });

            yield return KindOp(
                "export", kind, prefix + "export", "export SimaticML XML files",
                "Export " + label + "s as SimaticML XML via " + opennessType + ".Export(FileInfo, ExportOptions): one with name or "
                + "many with names / groupPath / nameFilter. Returns: targetDirectory, exportedCount, items[].status.",
                Req(),
                new[]
                {
                    Param("path", PProject),
                    Param("device", PPlcDevice),
                    Param("name", "Optional single object name."),
                    Param("names", PNames),
                    Param("groupPath", PGroupPath),
                    Param("nameFilter", PNameFilter),
                    Param("recursive", PRecursive),
                    Param("targetPath", PPlcExportTargetPath),
                    Param("overwrite", "Optional; default true replaces existing .xml files, false skips them."),
                    Param("exportMode", PExportMode),
                    Param("summaryOnly", PSummaryOnly)
                },
                readOnly: true);

            yield return KindOp(
                "import", kind, prefix + "import", "import SimaticML XML",
                "Import " + label + "s from a SimaticML XML file (from export) into groupPath via Import(FileInfo, ImportOptions). "
                + "Returns: imported, count, items[].name.",
                Req("sourcePath"),
                new[] { Param("path", PProject), Param("device", PPlcDevice), Param("groupPath", PGroupPath), Param("sourcePath", PImportSourcePath), Param("importMode", PImportMode) },
                destructive: true);

            yield return KindOp(
                "delete", kind, prefix + "delete", "delete object",
                "Delete one " + label + " via " + opennessType + ".Delete().",
                Req("name"),
                new[] { Param("path", PProject), Param("device", PPlcDevice), Param("name", "Object name; searched recursively below groupPath."), Param("groupPath", PGroupPath) },
                destructive: true);

            yield return KindOp(
                "groupList", kind, prefix + "group.list", "enumerate folders",
                "List user " + folderLabel + "s recursively. Returns groupPath, name, itemCount, childGroupCount.",
                Req(),
                new[] { Param("path", PProject), Param("device", PPlcDevice), Param("groupPath", PGroupPath + " Optional subtree root."), Param("nameFilter", PNameFilter) });

            yield return KindOp(
                "groupCreate", kind, prefix + "group.create", "create folder",
                "Create a user " + folderLabel + " via Groups.Create.",
                Req("name"),
                new[] { Param("path", PProject), Param("device", PPlcDevice), Param("name", "New user folder name."), Param("parentGroupPath", "Optional parent folder; default root.") });

            yield return KindOp(
                "groupDelete", kind, prefix + "group.delete", "delete folder",
                "Delete a user " + folderLabel + "; the root folder cannot be deleted.",
                Req("groupPath"),
                new[] { Param("path", PProject), Param("device", PPlcDevice), Param("groupPath", "User folder path, slash-separated.") },
                destructive: true);

            yield return KindOp(
                "groupRename", kind, prefix + "group.rename", "rename folder",
                "Rename a user " + folderLabel + ".",
                Req("groupPath", "newName"),
                new[] { Param("path", PProject), Param("device", PPlcDevice), Param("groupPath", "User folder path, slash-separated."), Param("newName", "New folder name.") });
        }

        private static string BridgeSegmentFor(string kind)
        {
            switch (kind)
            {
                case "tagTable":
                    return "tag_table";
                case "watchTable":
                    return "watch_table";
                case "technologyObject":
                    return "technology_object";
                default:
                    return kind;
            }
        }
    }
}
