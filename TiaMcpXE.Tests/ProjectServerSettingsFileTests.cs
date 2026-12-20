// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Linq;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class ProjectServerSettingsFileTests
    {
        private static string Settings(string aliasesJson) =>
            "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n"
            + "<Settings xmlns=\"http://www.siemens.com/Automation/2009/SettingsData\" version=\"2100.300.4.1.0\" changeCounter=\"12\">\r\n"
            + "  <SettingNode name=\"General\"><Setting name=\"Language\"><String>en-US</String></Setting></SettingNode>\r\n"
            + (aliasesJson == null
                ? string.Empty
                : "  <SettingNode name=\"Multiuser\">\r\n    <Setting name=\"Aliases\">\r\n      <String>"
                  + System.Security.SecurityElement.Escape(aliasesJson) + "</String>\r\n    </Setting>\r\n  </SettingNode>\r\n")
            + "</Settings>";

        [TestMethod]
        public void Parse_ReadsAliasesWithHostPortAndLocalServer()
        {
            var servers = ProjectServerSettingsFile.Parse(
                Settings("{\"Local Project Server\":\"net.tcp://localhost:9337/\",\"Server1\":\"https://Server1.example:8735/\",\"Plain\":\"http://plain.example/\"}"),
                "V21");

            Assert.AreEqual(3, servers.Count);
            Assert.IsTrue(servers[0].Local);
            Assert.AreEqual("Server1", servers[1].Alias);
            Assert.AreEqual("server1.example", servers[1].Host);
            Assert.AreEqual(8735, servers[1].Port);
            Assert.IsFalse(servers[1].Local);
            Assert.AreEqual("V21", servers[1].Version);
            Assert.AreEqual(80, servers[2].Port);
        }

        [TestMethod]
        public void Parse_WithoutMultiuserSettingIsEmpty()
        {
            Assert.AreEqual(0, ProjectServerSettingsFile.Parse(Settings(null), "V19").Count);
            Assert.AreEqual(0, ProjectServerSettingsFile.Parse(Settings(string.Empty), "V19").Count);
        }

        [TestMethod]
        public void ReadAll_ReadsEveryVersionAndReportsBrokenFiles()
        {
            var root = Path.Combine(Path.GetTempPath(), "TiaMcpXE-pstest-" + Guid.NewGuid().ToString("N"));
            try
            {
                void Write(string folder, string text)
                {
                    var dir = Path.Combine(root, folder, "Settings");
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(Path.Combine(dir, "Settings.xml"), text, new UTF8Encoding(true));
                }

                Write("Portal V20", Settings("{\"Local Project Server\":\"net.tcp://localhost:9237/\",\"abd\":\"https://server.example:8735/\"}"));
                Write("Portal V19", Settings("{\"Local Project Server\":\"net.tcp://localhost:9137/\",\"abc\":\"https://server.example:8735/\"}"));
                Write("Portal V21", "<Settings><SettingNode name=\"Multiuser\"><Setting name=\"Aliases\"><String>{not json");
                Directory.CreateDirectory(Path.Combine(root, "Portal V18"));
                Directory.CreateDirectory(Path.Combine(root, "Other"));

                var result = ProjectServerSettingsFile.ReadAll(root);

                CollectionAssert.AreEqual(new[] { "V19", "V20" }, result.ReadVersions);
                Assert.AreEqual(1, result.Errors.Count);
                StringAssert.StartsWith(result.Errors[0], "V21 settings: ");

                var suggestions = ProjectServerDiscovery.Suggest(result.Servers, new string[0]);
                Assert.AreEqual(1, suggestions.Count);
                Assert.AreEqual("server.example:8735", suggestions[0].Address);
                Assert.AreEqual("abc (V19), abd (V20)", suggestions[0].Description);
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        }

        [TestMethod]
        public void ReadAll_MissingFolderIsEmpty()
        {
            var result = ProjectServerSettingsFile.ReadAll(Path.Combine(Path.GetTempPath(), "TiaMcpXE-missing-" + Guid.NewGuid().ToString("N")));
            Assert.AreEqual(0, result.Servers.Count);
            Assert.AreEqual(0, result.ReadVersions.Count);
            Assert.AreEqual(0, result.Errors.Count);
        }
    }
}
