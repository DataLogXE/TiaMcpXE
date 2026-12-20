// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Message kinds between the orchestrator (TiaMcpXE.UI) and a worker process (TiaMcpXE.Worker) on the worker pipe.
    /// One duplex pipe carries all messages; the worker reads it on a pool thread, never on the
    /// Openness STA thread, so heartbeats and cancellations are answered while a long Openness call runs.
    /// </summary>
    public static class WorkerMessageTypes
    {
        /// <summary>O → W, first message: the token the orchestrator passed on the worker's stdin.</summary>
        public const string Auth = "auth";

        /// <summary>W → O after a valid <see cref="Auth"/>: protocol version, build id, process id, loaded Openness.</summary>
        public const string Hello = "hello";

        /// <summary>O → W: run one bridge method.</summary>
        public const string Call = "call";

        /// <summary>W → O: a call finished with a result.</summary>
        public const string Result = "result";

        /// <summary>W → O: a call failed (error code, message, hint, details).</summary>
        public const string Error = "error";

        /// <summary>O → W: cancel a call; effective while it waits or between items of a bulk loop.</summary>
        public const string Cancel = "cancel";

        /// <summary>O → W: liveness probe; the worker answers with <see cref="State"/>.</summary>
        public const string Ping = "ping";

        /// <summary>W → O: session state snapshot (answer to <see cref="Ping"/> and after every call).</summary>
        public const string State = "state";

        /// <summary>W → O: the call left the queue and runs on the STA thread.</summary>
        public const string Started = "started";

        /// <summary>W → O: the call left the STA thread.</summary>
        public const string Completed = "completed";

        /// <summary>W → O: notice for the client of a call.</summary>
        public const string Notice = "notice";

        /// <summary>W → O: an argument the bridge filled in (<c>defaulted</c>).</summary>
        public const string Default = "default";

        /// <summary>W → O: progress of a bulk loop.</summary>
        public const string Progress = "progress";

        /// <summary>W → O: a bulk loop stopped after cancellation.</summary>
        public const string Stopped = "stopped";

        /// <summary>W → O: one bridge log line.</summary>
        public const string Log = "log";

        /// <summary>O → W: end the session (detach, or close a TIA instance the worker started) and exit.</summary>
        public const string Shutdown = "shutdown";
    }

    /// <summary>One message on the worker pipe. Unused members stay null and are not written.</summary>
    public sealed class WorkerMessage
    {
        [JsonPropertyName("type")]
        public string Type { get; set; }

        [JsonPropertyName("callId")]
        public string CallId { get; set; }

        [JsonPropertyName("token")]
        public string Token { get; set; }

        [JsonPropertyName("clientId")]
        public string ClientId { get; set; }

        [JsonPropertyName("clientName")]
        public string ClientName { get; set; }

        [JsonPropertyName("method")]
        public string Method { get; set; }

        [JsonPropertyName("args")]
        public Dictionary<string, string> Args { get; set; }

        [JsonPropertyName("readOnly")]
        public bool? ReadOnly { get; set; }

        [JsonPropertyName("result")]
        public JsonElement? Result { get; set; }

        [JsonPropertyName("error")]
        public WorkerError Error { get; set; }

        [JsonPropertyName("text")]
        public string Text { get; set; }

        [JsonPropertyName("key")]
        public string Key { get; set; }

        [JsonPropertyName("value")]
        public string Value { get; set; }

        [JsonPropertyName("done")]
        public int? Done { get; set; }

        [JsonPropertyName("total")]
        public int? Total { get; set; }

        [JsonPropertyName("current")]
        public string Current { get; set; }

        [JsonPropertyName("state")]
        public WorkerSessionState State { get; set; }

        [JsonPropertyName("hello")]
        public WorkerHello Hello { get; set; }

        [JsonPropertyName("save")]
        public bool? Save { get; set; }

        /// <summary>
        /// O → W with every <see cref="WorkerMessageTypes.Call"/>: the target addresses the user allowed for reading in
        /// this run of TiaMcpXE.UI (<see cref="AllowedTargetAddresses"/>); missing means none.
        /// </summary>
        [JsonPropertyName("allowedAddresses")]
        public string[] AllowedAddresses { get; set; }

        /// <summary>
        /// O → W with every <see cref="WorkerMessageTypes.Call"/>: the target addresses the user allowed for writing in
        /// this run of TiaMcpXE.UI (<see cref="AllowedTargetAddresses.AllowedWrite"/>); missing means none.
        /// </summary>
        [JsonPropertyName("allowedWriteAddresses")]
        public string[] AllowedWriteAddresses { get; set; }

        /// <summary>
        /// O → W with every <see cref="WorkerMessageTypes.Call"/>: the remote Multiuser project servers the user ticked for reading in
        /// this run of TiaMcpXE.UI (<see cref="AllowedProjectServers"/>); missing means none.
        /// </summary>
        [JsonPropertyName("allowedProjectServers")]
        public string[] AllowedProjectServers { get; set; }

        /// <summary>
        /// Remote project servers the user ticked for changes in this run of TiaMcpXE.UI
        /// (<see cref="TiaMcpXE.Bridge.AllowedProjectServers.AllowedWrite"/>); missing means none.
        /// </summary>
        [JsonPropertyName("allowedWriteProjectServers")]
        public string[] AllowedWriteProjectServers { get; set; }

        /// <summary>
        /// Remote project servers the user ticked for deleting sessions in this run of TiaMcpXE.UI
        /// (<see cref="TiaMcpXE.Bridge.AllowedProjectServers.AllowedDelete"/>); missing means none.
        /// </summary>
        [JsonPropertyName("allowedDeleteProjectServers")]
        public string[] AllowedDeleteProjectServers { get; set; }
    }

    /// <summary>Handshake data of a worker (<c>hello</c>).</summary>
    public sealed class WorkerHello
    {
        [JsonPropertyName("protocolVersion")]
        public int ProtocolVersion { get; set; }

        [JsonPropertyName("buildId")]
        public string BuildId { get; set; }

        [JsonPropertyName("processId")]
        public int ProcessId { get; set; }

        [JsonPropertyName("tiaVersion")]
        public string TiaVersion { get; set; }

        [JsonPropertyName("opennessDirectory")]
        public string OpennessDirectory { get; set; }
    }

    /// <summary>A failed call as the worker mapped it (<see cref="McpErrorMapper"/>), ready to rethrow in the orchestrator.</summary>
    public sealed class WorkerError
    {
        [JsonPropertyName("code")]
        public string Code { get; set; }

        [JsonPropertyName("message")]
        public string Message { get; set; }

        /// <summary>Hint the exception carried itself; null lets the orchestrator add the tool-specific default hint.</summary>
        [JsonPropertyName("hint")]
        public string Hint { get; set; }

        [JsonPropertyName("details")]
        public JsonElement? Details { get; set; }

        /// <summary>Type name of an unexpected exception (null for <see cref="TiaMcpException"/>).</summary>
        [JsonPropertyName("exceptionType")]
        public string ExceptionType { get; set; }
    }

    /// <summary>
    /// Session state the orchestrator needs without a round trip into Openness (router status, instance list, UI).
    /// The worker reads it from bridge fields only, never on the STA thread.
    /// </summary>
    public sealed class WorkerSessionState
    {
        [JsonPropertyName("connectionState")]
        public string ConnectionState { get; set; }

        [JsonPropertyName("activeDllPath")]
        public string ActiveDllPath { get; set; }

        [JsonPropertyName("bridgeReady")]
        public bool BridgeReady { get; set; }

        [JsonPropertyName("portalConnected")]
        public bool PortalConnected { get; set; }

        [JsonPropertyName("attachedProcessId")]
        public int? AttachedProcessId { get; set; }

        [JsonPropertyName("portalOwned")]
        public bool PortalOwned { get; set; }

        [JsonPropertyName("portalMode")]
        public string PortalMode { get; set; }

        [JsonPropertyName("staQueueDepth")]
        public int StaQueueDepth { get; set; }

        [JsonPropertyName("staCurrentWorkName")]
        public string StaCurrentWorkName { get; set; }

        [JsonPropertyName("tiaStatus")]
        public TiaStatusSnapshot TiaStatus { get; set; }
    }

    /// <summary>
    /// Frames on the worker pipe: 4-byte little-endian length, then that many bytes of UTF-8 JSON
    /// (<see cref="WorkerMessage"/>). Writes are serialized by the caller.
    /// </summary>
    public static class WorkerFraming
    {
        /// <summary>Version of this protocol; orchestrator and worker refuse each other on a mismatch.</summary>
        public const int ProtocolVersion = 1;

        /// <summary>Largest accepted frame; larger results go through <c>fullResultPath</c> files instead.</summary>
        public const int MaxFrameBytes = 256 * 1024 * 1024;

        private static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        };

        public static byte[] Encode(WorkerMessage message)
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(message, Options);
            var frame = new byte[4 + payload.Length];
            BitConverter.GetBytes(payload.Length).CopyTo(frame, 0);
            Buffer.BlockCopy(payload, 0, frame, 4, payload.Length);
            return frame;
        }

        public static async Task WriteAsync(Stream stream, WorkerMessage message, CancellationToken cancellationToken)
        {
            var frame = Encode(message);
            await stream.WriteAsync(frame, 0, frame.Length, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Next message, or null at a clean end of stream between frames.</summary>
        public static async Task<WorkerMessage> ReadAsync(Stream stream, CancellationToken cancellationToken)
        {
            var header = new byte[4];
            if (!await ReadExactlyAsync(stream, header, header.Length, allowEndAtStart: true, cancellationToken).ConfigureAwait(false))
            {
                return null;
            }

            var length = BitConverter.ToInt32(header, 0);
            if (length < 0 || length > MaxFrameBytes)
            {
                throw new InvalidDataException("Worker frame length " + length + " is out of range.");
            }

            var payload = new byte[length];
            await ReadExactlyAsync(stream, payload, length, allowEndAtStart: false, cancellationToken).ConfigureAwait(false);
            return JsonSerializer.Deserialize<WorkerMessage>(payload, Options)
                ?? throw new InvalidDataException("Worker frame holds no message.");
        }

        private static async Task<bool> ReadExactlyAsync(
            Stream stream,
            byte[] buffer,
            int count,
            bool allowEndAtStart,
            CancellationToken cancellationToken)
        {
            var offset = 0;
            while (offset < count)
            {
                var read = await stream.ReadAsync(buffer, offset, count - offset, cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    if (offset == 0 && allowEndAtStart)
                    {
                        return false;
                    }

                    throw new EndOfStreamException("Worker pipe closed inside a frame (" + offset + " of " + count + " bytes).");
                }

                offset += read;
            }

            return true;
        }

        /// <summary>Compares two tokens in constant time so a wrong token reveals nothing about the right one.</summary>
        public static bool TokensEqual(string expected, string actual)
        {
            if (expected == null || actual == null)
            {
                return false;
            }

            var a = Encoding.UTF8.GetBytes(expected);
            var b = Encoding.UTF8.GetBytes(actual);
            var diff = a.Length ^ b.Length;
            for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
            {
                diff |= a[i] ^ b[i];
            }

            return diff == 0;
        }
    }
}
