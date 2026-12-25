// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// A CPU with protocol S7comm on 127.0.0.1 for the tests of TiaPlcOnline: it answers with what S7-PLCSIM V5.4 answered
    /// (Data\S7CommPlcSim300.txt, S7-300 with the program of Data\Step7Stl300.zip) and serves Read Var for any address from
    /// a memory where every byte holds its own address modulo 256 (MW10 is 16#0A0B); data blocks above 50 do not exist.
    /// </summary>
    internal sealed class ReplayS7CommCpu : IDisposable
    {
        private static readonly byte[] DataHeader = { 0x02, 0xF0, 0x80 };

        private readonly TcpListener _listener = new TcpListener(IPAddress.Loopback, 0);
        private readonly List<string> _lines;
        private readonly Dictionary<string, RecordedBlock> _blocks = new Dictionary<string, RecordedBlock>();

        public ReplayS7CommCpu()
        {
            _lines = File.ReadAllLines(Path.Combine(RepositorySource.RepositoryRoot, "TiaMcpXE.Tests", "Data", "S7CommPlcSim300.txt"))
                .Where(l => l.StartsWith("> ", StringComparison.Ordinal) || l.StartsWith("< ", StringComparison.Ordinal))
                .ToList();
            LoadBlocks();
            _listener.Start();
            Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = AcceptAsync();
        }

        public int Port { get; }

        public void Dispose()
        {
            _listener.Stop();
        }

        private static byte[] Bytes(string line)
        {
            var hex = line.Substring(2).Trim();
            return Enumerable.Range(0, hex.Length / 2).Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray();
        }

        /// <summary>A request without its reference number.</summary>
        private static string Key(byte[] pdu)
        {
            var copy = (byte[])pdu.Clone();
            copy[4] = copy[5] = 0;
            return BitConverter.ToString(copy);
        }

        private static string BlockName(byte[] pdu)
        {
            return BitConverter.ToString(pdu, pdu.Length - 9);
        }

        /// <summary>The recorded uploads by block: start (1D), parts (1E) and end (1F).</summary>
        private void LoadBlocks()
        {
            string name = null;
            RecordedBlock block = null;
            for (var i = 0; i + 1 < _lines.Count; i++)
            {
                if (_lines[i][0] != '>' || _lines[i + 1][0] != '<')
                {
                    continue;
                }

                var request = Bytes(_lines[i]);
                var answer = Bytes(_lines[i + 1]);
                if (request[1] != 1 || request.Length < 11)
                {
                    continue;
                }

                if (request[10] == 0x1D && answer[1] == 3)
                {
                    name = BlockName(request);
                    block = new RecordedBlock { Start = answer };
                }
                else if (request[10] == 0x1E && block != null)
                {
                    block.Parts.Add(answer);
                }
                else if (request[10] == 0x1F && block != null)
                {
                    block.End = answer;
                    if (!_blocks.ContainsKey(name))
                    {
                        _blocks[name] = block;
                    }

                    block = null;
                }
            }
        }

        private async Task AcceptAsync()
        {
            while (true)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync().ConfigureAwait(false);
                }
                catch (Exception ex) when (ex is ObjectDisposedException || ex is SocketException || ex is InvalidOperationException)
                {
                    return;
                }

                _ = Task.Run(() => Serve(client));
            }
        }

        private void Serve(TcpClient client)
        {
            using (client)
            {
                try
                {
                    Answer(client.GetStream());
                }
                catch (Exception ex) when (ex is IOException || ex is ObjectDisposedException)
                {
                    // The client closed the connection.
                }
            }
        }

        private void Answer(Stream stream)
        {
            var answers = new Dictionary<string, Queue<byte[]>>();
            var pushes = new Queue<byte[]>();
            LoadAnswers(answers, pushes);
            RecordedBlock block = null;
            var part = 0;
            while (true)
            {
                var head = Read(stream, 4);
                var body = Read(stream, ((head[2] << 8) | head[3]) - 4);
                if (body[1] == 0xE0)
                {
                    // A connection request of S7CommPlus: a CPU of this kind closes the connection.
                    if (Encoding.ASCII.GetString(body).Contains("SIMATIC-ROOT"))
                    {
                        return;
                    }

                    var confirm = new byte[] { 0xD0, body[4], body[5], 0, 1 }.Concat(body.Skip(6)).ToArray();
                    Send(stream, new[] { (byte)confirm.Length }.Concat(confirm).ToArray());
                    continue;
                }

                var pdu = body.Skip(3).ToArray();
                var function = pdu[1] == 1 && pdu.Length > 10 ? pdu[10] : 0;
                byte[] answer;
                if (function == 0x1D)
                {
                    part = 0;
                    answer = _blocks.TryGetValue(BlockName(pdu), out block)
                        ? block.Start
                        : new byte[] { 0x32, 2, 0, 0, 0, 0, 0, 0, 0, 0, 0xD2, 0x09 };
                }
                else if (function == 0x1E)
                {
                    answer = block.Parts[part++];
                }
                else if (function == 0x1F)
                {
                    answer = block.End;
                }
                else if (answers.TryGetValue(Key(pdu), out var recorded) || answers.TryGetValue(Key(AllIdentification(pdu)), out recorded))
                {
                    answer = recorded.Count > 1 ? recorded.Dequeue() : recorded.Peek();
                }
                else if (function == 4)
                {
                    answer = ReadVar(pdu);
                }
                else
                {
                    return;
                }

                SendPdu(stream, answer, pdu);

                // The results of a started job follow its confirmation.
                while (pdu[1] == 7 && pdu.Length > 15 && (pdu[15] & 0x0F) == 1 && pushes.Count > 0)
                {
                    SendPdu(stream, pushes.Dequeue(), null);
                }
            }
        }

        /// <summary>
        /// The question for one record of the identification (SZL 16#0011, index 1) as the recorded one for all of them,
        /// which holds that record too; every other request unchanged.
        /// </summary>
        private static byte[] AllIdentification(byte[] pdu)
        {
            var copy = (byte[])pdu.Clone();
            var end = copy.Length - 4;
            if (pdu[1] == 7 && end > 0 && copy[end] == 0 && copy[end + 1] == 0x11 && copy[end + 2] == 0 && copy[end + 3] == 1)
            {
                copy[end + 3] = 0;
            }

            return copy;
        }

        /// <summary>The recorded answers by request; an answer without a request before it is a push of a running job.</summary>
        private void LoadAnswers(IDictionary<string, Queue<byte[]>> answers, Queue<byte[]> pushes)
        {
            string request = null;
            foreach (var line in _lines)
            {
                if (line[0] == '>')
                {
                    request = Key(Bytes(line));
                }
                else if (request == null)
                {
                    pushes.Enqueue(Bytes(line));
                }
                else
                {
                    if (!answers.TryGetValue(request, out var queue))
                    {
                        answers[request] = queue = new Queue<byte[]>();
                    }

                    queue.Enqueue(Bytes(line));
                    request = null;
                }
            }
        }

        private static byte[] ReadVar(byte[] pdu)
        {
            var count = pdu[11];
            var data = new List<byte>();
            for (var i = 0; i < count; i++)
            {
                var item = pdu.Skip(12 + (12 * i)).Take(12).ToArray();
                var length = (item[4] << 8) | item[5];
                var block = (item[6] << 8) | item[7];
                var address = ((item[9] << 16) | (item[10] << 8) | item[11]) / 8;
                if (item[8] == 0x84 && block > 50)
                {
                    data.AddRange(new byte[] { 0x0A, 0, 0, 0 });
                }
                else if (item[3] == 1)
                {
                    data.AddRange(new byte[] { 0xFF, 3, 0, 1, 1 });
                }
                else if (item[3] == 0x1C || item[3] == 0x1D)
                {
                    data.AddRange(new byte[] { 0xFF, 9, 0, 2, 0, 7 });
                }
                else
                {
                    data.AddRange(new byte[] { 0xFF, 4, (byte)((length * 8) >> 8), (byte)(length * 8) });
                    data.AddRange(Enumerable.Range(address, length).Select(b => (byte)b));
                }

                if (data.Count % 2 != 0 && i < count - 1)
                {
                    data.Add(0);
                }
            }

            return new byte[] { 0x32, 3, 0, 0, 0, 0, 0, 2, (byte)(data.Count >> 8), (byte)data.Count, 0, 0, 4, count }.Concat(data).ToArray();
        }

        private static void SendPdu(Stream stream, byte[] answer, byte[] request)
        {
            var pdu = (byte[])answer.Clone();
            if (request != null)
            {
                pdu[4] = request[4];
                pdu[5] = request[5];
            }

            Send(stream, DataHeader.Concat(pdu).ToArray());
        }

        private static void Send(Stream stream, byte[] body)
        {
            var length = body.Length + 4;
            var packet = new byte[] { 3, 0, (byte)(length >> 8), (byte)length }.Concat(body).ToArray();
            stream.Write(packet, 0, packet.Length);
        }

        private static byte[] Read(Stream stream, int length)
        {
            var buffer = new byte[length];
            var read = 0;
            while (read < length)
            {
                var got = stream.Read(buffer, read, length - read);
                if (got == 0)
                {
                    throw new EndOfStreamException();
                }

                read += got;
            }

            return buffer;
        }

        private sealed class RecordedBlock
        {
            public byte[] Start { get; set; }

            public List<byte[]> Parts { get; } = new List<byte[]>();

            public byte[] End { get; set; }
        }
    }
}
