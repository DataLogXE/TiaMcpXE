// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// TiaStep7Project: reads STEP 7 V5 projects and libraries (S7-300/400) without STEP 7 and without TIA Portal. The
    /// read itself runs in TiaMcpXE.OfflineReader.exe with OpenPEData (<see cref="OfflineReaderClient"/>); this class
    /// checks the arguments and paths and builds the result. It runs in the MCP host, independent of any TIA session.
    /// </summary>
    public sealed class TiaStep7ProjectOperations
    {
        /// <summary>Prefix of the bridge methods of TiaStep7Project.</summary>
        public const string MethodPrefix = "step7project.";

        /// <summary>Prefix of the operations in a request to the reader process.</summary>
        public const string ReaderPrefix = "step7.";

        private readonly OfflineReaderClient _reader;

        public TiaStep7ProjectOperations(OfflineReaderClient reader)
        {
            _reader = reader ?? throw new ArgumentNullException(nameof(reader));
        }

        /// <summary>Runs one step7project.* bridge method; returns a JSON-serializable result.</summary>
        public async Task<object> ExecuteAsync(string method, StringLookupArgs args, CancellationToken cancellationToken)
        {
            var readerArguments = new Dictionary<string, string>(StringComparer.Ordinal);
            string operation;
            string exportTarget = null;
            switch (method)
            {
                case "step7project.overview":
                    operation = "overview";
                    break;
                case "step7project.blocks":
                    operation = "blocks";
                    Pass(readerArguments, "program", args.Get("program", null));
                    Pass(readerArguments, "type", args.Get("type", null));
                    Pass(readerArguments, "name", args.Get("name", null));
                    Pass(readerArguments, "maxItems", args.Get("maxItems", null));
                    Pass(readerArguments, "cursor", args.Get("cursor", null));
                    break;
                case "step7project.block_source":
                    operation = "blockSource";
                    Pass(readerArguments, "block", Required(args.Get("block", null), "block", "a block as type and number (FC2) or its symbol, a JSON array of those or a wildcard (TiaStep7Project(blocks) lists them)"));
                    Pass(readerArguments, "program", args.Get("program", null));
                    Pass(readerArguments, "mnemonics", args.Get("mnemonics", null));
                    break;
                case "step7project.db_values":
                    operation = "dbValues";
                    Pass(readerArguments, "block", Required(args.Get("block", null), "block", "one data block as DB and number (DB1) or its symbol (TiaStep7Project(blocks) with type DB lists them)"));
                    Pass(readerArguments, "program", args.Get("program", null));
                    Pass(readerArguments, "name", args.Get("name", null));
                    Pass(readerArguments, "maxItems", args.Get("maxItems", null));
                    Pass(readerArguments, "cursor", args.Get("cursor", null));
                    break;
                case "step7project.symbols":
                    operation = "symbols";
                    Pass(readerArguments, "program", args.Get("program", null));
                    Pass(readerArguments, "name", args.Get("name", null));
                    Pass(readerArguments, "maxItems", args.Get("maxItems", null));
                    Pass(readerArguments, "cursor", args.Get("cursor", null));
                    break;
                case "step7project.sources":
                    operation = "sources";
                    Pass(readerArguments, "program", args.Get("program", null));
                    Pass(readerArguments, "name", args.Get("name", null));
                    Pass(readerArguments, "maxItems", args.Get("maxItems", null));
                    Pass(readerArguments, "cursor", args.Get("cursor", null));
                    exportTarget = args.Get("targetPath", null);
                    break;
                case "step7project.hardware":
                    operation = "hardware";
                    Pass(readerArguments, "name", args.Get("name", null));
                    Pass(readerArguments, "format", args.Get("format", null));
                    break;
                case "step7project.networks":
                    operation = "networks";
                    Pass(readerArguments, "format", args.Get("format", null));
                    break;
                default:
                    throw new TiaMcpException(McpErrorCodes.MethodNotFound, "Unknown method: " + method);
            }

            var timeout = TiaProjectFileOperations.ReadTimeout(args.Get("timeoutSeconds", null));
            var fullPath = TiaMcpPathGuard.EnsureFileOrDirectoryExists(
                Required(args.Get("path", null), "path", "a STEP 7 V5 project or library: its folder, its .s7p or .s7l file or a .zip archive of it"),
                "STEP 7 project");
            if (!string.IsNullOrWhiteSpace(exportTarget))
            {
                readerArguments["targetPath"] = TiaMcpPathGuard.EnsureOutputDirectoryOutside(exportTarget, ProjectDirectoryOf(fullPath), "targetPath");
            }

            var response = await _reader.InvokeAsync(ReaderPrefix + operation, fullPath, readerArguments, timeout, cancellationToken).ConfigureAwait(false);
            var result = new Dictionary<string, object>(StringComparer.Ordinal) { ["path"] = fullPath };
            if (response.File.ValueKind == JsonValueKind.Object)
            {
                foreach (var property in response.File.EnumerateObject())
                {
                    if (property.Name != "path")
                    {
                        result[property.Name] = property.Value;
                    }
                }
            }

            result[operation] = response.Data;
            result["reader"] = new { durationMs = response.ElapsedMs };
            return result;
        }

        /// <summary>The project folder that must not be written into; null for an archive.</summary>
        internal static string ProjectDirectoryOf(string fullPath)
        {
            if (Directory.Exists(fullPath))
            {
                return fullPath;
            }

            return string.Equals(Path.GetExtension(fullPath), ".zip", StringComparison.OrdinalIgnoreCase) ? null : Path.GetDirectoryName(fullPath);
        }

        private static string Required(string value, string key, string what)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                throw new ArgumentException("args." + key + " is required: " + what + ".");
            }

            return value;
        }

        private static void Pass(IDictionary<string, string> target, string key, string value)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                target[key] = value.Trim();
            }
        }
    }
}
