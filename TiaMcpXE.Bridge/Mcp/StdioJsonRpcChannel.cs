// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Reads and writes MCP JSON-RPC messages over stdio using <c>Content-Length</c>-framed payloads
    /// (newline-delimited header, CRLF-separated body prefix).
    /// </summary>
    public sealed class StdioJsonRpcChannel
    {
        private readonly Stream _input;
        private readonly Stream _output;
        private readonly JsonSerializerOptions _jsonOptions = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        public StdioJsonRpcChannel(Stream input, Stream output)
        {
            _input = input ?? throw new ArgumentNullException(nameof(input));
            _output = output ?? throw new ArgumentNullException(nameof(output));
        }

        public JsonDocument ReadMessage()
        {
            var contentLength = ReadContentLength();
            if (contentLength <= 0)
            {
                throw new InvalidDataException("Missing Content-Length header.");
            }

            var buffer = new byte[contentLength];
            ReadExactly(buffer, contentLength);
            return JsonDocument.Parse(buffer);
        }

        public void WriteMessage(JsonElement payload)
        {
            var json = JsonSerializer.Serialize(payload, _jsonOptions);
            var jsonBytes = Encoding.UTF8.GetBytes(json);
            var header = Encoding.ASCII.GetBytes("Content-Length: " + jsonBytes.Length + "\r\n\r\n");
            _output.Write(header, 0, header.Length);
            _output.Write(jsonBytes, 0, jsonBytes.Length);
            _output.Flush();
        }

        private int ReadContentLength()
        {
            string line;
            var contentLength = -1;
            while ((line = ReadAsciiLine()) != null)
            {
                if (line.Length == 0)
                {
                    break;
                }

                const string prefix = "Content-Length:";
                if (line.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    var value = line.Substring(prefix.Length).Trim();
                    if (int.TryParse(value, out var parsed))
                    {
                        contentLength = parsed;
                    }
                }
            }

            if (line == null)
            {
                throw new EndOfStreamException();
            }

            return contentLength;
        }

        private string ReadAsciiLine()
        {
            var bytes = new List<byte>();
            while (true)
            {
                var raw = _input.ReadByte();
                if (raw < 0)
                {
                    return bytes.Count == 0 ? null : Encoding.ASCII.GetString(bytes.ToArray());
                }

                if (raw == '\n')
                {
                    break;
                }

                if (raw != '\r')
                {
                    bytes.Add((byte)raw);
                }
            }

            return Encoding.ASCII.GetString(bytes.ToArray());
        }

        private void ReadExactly(byte[] buffer, int length)
        {
            var offset = 0;
            while (offset < length)
            {
                var read = _input.Read(buffer, offset, length - offset);
                if (read <= 0)
                {
                    throw new EndOfStreamException("Unexpected end of stream while reading JSON-RPC body.");
                }

                offset += read;
            }
        }
    }
}
