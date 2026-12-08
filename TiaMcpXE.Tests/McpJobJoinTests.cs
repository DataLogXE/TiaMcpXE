// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Joining an identical running call (McpJobManager.IsSameCall) must stay within one client: reference run 2 on
    /// got the compile result of another client's TIA instance and project.
    /// </summary>
    [TestClass]
    public sealed class McpJobJoinTests
    {
        [TestMethod]
        public void IdenticalCallsOfTheSameClientAreJoined()
        {
            Assert.IsTrue(McpJobManager.IsSameCall(Compile("client-a"), Compile("client-a")));
        }

        [TestMethod]
        public void IdenticalCallsOfDifferentClientsAreNotJoined()
        {
            Assert.IsFalse(McpJobManager.IsSameCall(Compile("client-a"), Compile("client-b")),
                "another client may be bound to another TIA instance");
        }

        private static McpBridgeCall Compile(string clientId)
        {
            return new McpBridgeCall(
                "TiaPlcSoftware",
                "compile",
                "block",
                "tia.project.plc.block.compile",
                new Dictionary<string, string>(),
                new McpClientContext(clientId));
        }
    }
}
