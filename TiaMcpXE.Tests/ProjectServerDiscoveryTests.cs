// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class ProjectServerDiscoveryTests
    {
        private static DiscoveredProjectServer Server(string version, string alias, string host, int port, bool local = false) =>
            new DiscoveredProjectServer { Version = version, Alias = alias, Host = host, Port = port, Local = local };

        [TestMethod]
        public void Suggest_MergesTheSameServerOfSeveralVersionsWithDifferentNames()
        {
            var suggestions = ProjectServerDiscovery.Suggest(
                new[]
                {
                    Server("V20", "abd", "server.example", 8735),
                    Server("V19", "abc", "Server.Example", 8735),
                    Server("V21", "abd", "server.example", 8735)
                },
                new string[0]);

            Assert.AreEqual(1, suggestions.Count);
            Assert.AreEqual("server.example:8735", suggestions[0].Address);
            Assert.AreEqual("abc (V19), abd (V20, V21)", suggestions[0].Description);
        }

        [TestMethod]
        public void Suggest_KeepsOtherPortsApartAndLeavesOutLocalAndCoveredServers()
        {
            var suggestions = ProjectServerDiscovery.Suggest(
                new[]
                {
                    Server("V21", "Local", "localhost", 8735, local: true),
                    Server("V21", "A", "server.example", 8735),
                    Server("V21", "B", "server.example", 8736),
                    Server("V21", "C", "other.example", 8735),
                    Server("V21", "D", "third.example", 9000)
                },
                new[] { "other.example", "third.example:9000", "not valid entry" });

            CollectionAssert.AreEqual(
                new[] { "server.example:8735", "server.example:8736" },
                suggestions.Select(s => s.Address).ToArray());
        }

        [TestMethod]
        public void ParseServerList_ReadsInProcessAndWorkerResults()
        {
            var inProcess = new
            {
                count = 2,
                servers = new object[]
                {
                    new { alias = "ProjectServer1", host = "server.example", port = 8735, protocol = "https", local = false, allowed = false },
                    new { alias = "Local", host = "localhost", port = 8735, protocol = "net.tcp", local = true, allowed = true }
                }
            };
            var fromObject = ProjectServerDiscovery.ParseServerList(inProcess, "V21");
            var fromJson = ProjectServerDiscovery.ParseServerList(JsonDocument.Parse(JsonSerializer.Serialize(inProcess)).RootElement, "V20");

            Assert.AreEqual(2, fromObject.Count);
            Assert.AreEqual("ProjectServer1", fromObject[0].Alias);
            Assert.AreEqual(8735, fromObject[0].Port);
            Assert.IsTrue(fromObject[1].Local);
            Assert.AreEqual("V20", fromJson[0].Version);
            Assert.AreEqual("server.example", fromJson[0].Host);
        }
    }
}
