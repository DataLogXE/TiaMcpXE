// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Evaluates recorded calls (the call transcripts) for the target criteria 4, 6 and 9: error rate, how many errors the
    /// client corrected with its next attempt, <c>INTERNAL_ERROR</c> occurrences, and timings per operation class
    /// (read, write, destructive) with the server's own share of the time.
    /// </summary>
    public static class McpCallStatistics
    {
        /// <summary>Calls of the same client allowed between an error and its successful retry (e.g. a help lookup).</summary>
        public const int CorrectionWindow = 3;

        /// <summary>Operation class of calls that only read (read-only operations and help).</summary>
        public const string ReadClass = "read";

        /// <summary>Operation class of calls that change TIA state without deleting or replacing.</summary>
        public const string WriteClass = "write";

        /// <summary>Operation class of destructive calls.</summary>
        public const string DestructiveClass = "destructive";

        /// <summary>Computes the statistics of <paramref name="calls"/> (transcript records, oldest first).</summary>
        public static Dictionary<string, object> Compute(IReadOnlyList<JsonElement> calls)
        {
            var records = calls.Select(Parse).ToList();
            var errors = records.Where(r => r.IsError).ToList();
            var corrected = 0;
            var notRetried = 0;
            foreach (var error in errors)
            {
                switch (ClassifyFollowUp(records, error))
                {
                    case FollowUp.Corrected:
                        corrected++;
                        break;
                    case FollowUp.NotRetried:
                        notRetried++;
                        break;
                }
            }

            var internalErrors = errors
                .Where(e => string.Equals(e.ErrorCode, McpErrorCodes.InternalError, StringComparison.Ordinal))
                .Select(e => new { startedAt = e.StartedAt, tool = e.Tool, operation = e.Operation, message = e.Message })
                .ToArray();

            var result = new Dictionary<string, object>(StringComparer.Ordinal)
            {
                ["callCount"] = records.Count,
                ["clientCount"] = records.Select(r => r.ClientId).Distinct(StringComparer.Ordinal).Count(),
                ["firstCall"] = records.FirstOrDefault()?.StartedAt,
                ["lastCall"] = records.LastOrDefault()?.StartedAt,
                ["errorCount"] = errors.Count,
                ["errorRatePercent"] = Percent(errors.Count, records.Count),
                ["correctedCount"] = corrected,
                ["correctionRatePercent"] = Percent(corrected, errors.Count),
                ["notRetriedCount"] = notRetried,
                ["jobCount"] = records.Count(r => r.IsDetached),
                ["internalErrorCount"] = internalErrors.Length,
                ["internalErrors"] = internalErrors,
                ["errorCodes"] = errors
                    .GroupBy(e => e.ErrorCode ?? "(none)", StringComparer.Ordinal)
                    .OrderByDescending(g => g.Count())
                    .ThenBy(g => g.Key, StringComparer.Ordinal)
                    .Select(g => new { errorCode = g.Key, count = g.Count() })
                    .ToArray(),
                ["failingOperations"] = errors
                    .GroupBy(e => e.Tool + "(" + e.Operation + ")", StringComparer.Ordinal)
                    .OrderByDescending(g => g.Count())
                    .ThenBy(g => g.Key, StringComparer.Ordinal)
                    .Take(10)
                    .Select(g => new { operation = g.Key, count = g.Count() })
                    .ToArray(),
                ["timings"] = new[] { ReadClass, WriteClass, DestructiveClass }
                    .Select(c => Timing(c, records.Where(r => r.OperationClass == c && r.DurationMs.HasValue && !r.IsDetached).ToList()))
                    .ToArray()
            };
            return result;
        }

        /// <summary>Returns the operation class of <paramref name="tool"/>(<paramref name="operation"/>) from the registry.</summary>
        public static string ClassifyOperation(string tool, string operation, string objectKind)
        {
            if (string.IsNullOrWhiteSpace(operation) || string.Equals(operation, McpToolRegistry.HelpOperation, StringComparison.OrdinalIgnoreCase))
            {
                return ReadClass;
            }

            var definition = McpToolRegistry.Tools.FirstOrDefault(t => string.Equals(t.Name, tool, StringComparison.OrdinalIgnoreCase));
            var candidates = definition?.Operations
                .Where(o => string.Equals(o.Operation, operation, StringComparison.OrdinalIgnoreCase))
                .ToArray() ?? new McpToolOperation[0];
            if (candidates.Length > 1 && !string.IsNullOrWhiteSpace(objectKind))
            {
                var byKind = candidates.Where(o => string.Equals(o.ObjectKind, objectKind, StringComparison.OrdinalIgnoreCase)).ToArray();
                if (byKind.Length > 0)
                {
                    candidates = byKind;
                }
            }

            if (candidates.Length > 0 && candidates.All(o => o.ReadOnly))
            {
                return ReadClass;
            }

            return candidates.Any(o => o.Destructive) ? DestructiveClass : WriteClass;
        }

        private enum FollowUp
        {
            Corrected,
            FailedAgain,
            NotRetried
        }

        /// <summary>
        /// An error counts as corrected when the same client calls the same tool and operation again within
        /// <see cref="CorrectionWindow"/> further calls and that call succeeds.
        /// </summary>
        private static FollowUp ClassifyFollowUp(List<CallRecord> records, CallRecord error)
        {
            var index = records.IndexOf(error);
            var seen = 0;
            for (var i = index + 1; i < records.Count && seen <= CorrectionWindow; i++)
            {
                var next = records[i];
                if (!string.Equals(next.ClientId, error.ClientId, StringComparison.Ordinal))
                {
                    continue;
                }

                seen++;
                if (string.Equals(next.Tool, error.Tool, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(next.Operation, error.Operation, StringComparison.OrdinalIgnoreCase))
                {
                    return next.IsError ? FollowUp.FailedAgain : FollowUp.Corrected;
                }
            }

            return FollowUp.NotRetried;
        }

        private static object Timing(string operationClass, List<CallRecord> records)
        {
            var durations = records.Select(r => r.DurationMs.Value).OrderBy(d => d).ToList();
            var overheads = records
                .Where(r => r.ExecMs.HasValue)
                .Select(r => Math.Max(0, r.DurationMs.Value - r.ExecMs.Value - (r.QueueMs ?? 0)))
                .OrderBy(d => d)
                .ToList();
            return new
            {
                operationClass,
                count = durations.Count,
                medianMs = Quantile(durations, 0.5),
                p95Ms = Quantile(durations, 0.95),
                maxMs = durations.Count == 0 ? (long?)null : durations[durations.Count - 1],
                serverOverheadMedianMs = Quantile(overheads, 0.5),
                serverOverheadP95Ms = Quantile(overheads, 0.95)
            };
        }

        /// <summary>Nearest-rank quantile of an ascending list; null when the list is empty.</summary>
        internal static long? Quantile(IReadOnlyList<long> ascending, double q)
        {
            if (ascending.Count == 0)
            {
                return null;
            }

            var rank = (int)Math.Ceiling(q * ascending.Count);
            return ascending[Math.Min(ascending.Count, Math.Max(1, rank)) - 1];
        }

        private static decimal? Percent(int part, int whole)
        {
            return whole == 0 ? (decimal?)null : Math.Round(100m * part / whole, 1);
        }

        private static CallRecord Parse(JsonElement call)
        {
            string objectKind = null;
            if (call.TryGetProperty("arguments", out var arguments) && arguments.ValueKind == JsonValueKind.Object
                && arguments.TryGetProperty("objectKind", out var kind) && kind.ValueKind == JsonValueKind.String)
            {
                objectKind = kind.GetString();
            }

            var record = new CallRecord
            {
                StartedAt = String(call, "startedAt") ?? String(call, "endedAt"),
                Tool = String(call, "tool") ?? string.Empty,
                Operation = String(call, "op") ?? string.Empty,
                ClientId = String(call, "clientId") ?? String(call, "client") ?? string.Empty,
                IsError = string.Equals(String(call, "outcome"), "error", StringComparison.Ordinal),
                IsDetached = string.Equals(String(call, "outcome"), "detached", StringComparison.Ordinal),
                ErrorCode = String(call, "errorCode"),
                Message = String(call, "message"),
                DurationMs = Number(call, "durationMs"),
                ExecMs = Number(call, "execMs"),
                QueueMs = Number(call, "queueMs")
            };
            record.OperationClass = ClassifyOperation(record.Tool, record.Operation, objectKind);
            return record;
        }

        private static string String(JsonElement element, string name)
        {
            return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;
        }

        private static long? Number(JsonElement element, string name)
        {
            return element.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number)
                ? number
                : (long?)null;
        }

        private sealed class CallRecord
        {
            public string StartedAt { get; set; }

            public string Tool { get; set; }

            public string Operation { get; set; }

            public string ClientId { get; set; }

            public bool IsError { get; set; }

            public bool IsDetached { get; set; }

            public string ErrorCode { get; set; }

            public string Message { get; set; }

            public long? DurationMs { get; set; }

            public long? ExecMs { get; set; }

            public long? QueueMs { get; set; }

            public string OperationClass { get; set; }

            public override string ToString()
            {
                return string.Format(CultureInfo.InvariantCulture, "{0}({1}) {2}", Tool, Operation, IsError ? ErrorCode : "ok");
            }
        }
    }
}
