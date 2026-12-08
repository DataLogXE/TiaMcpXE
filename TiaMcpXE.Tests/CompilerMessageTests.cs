// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class CompilerMessageTests
    {
        public sealed class FakeMessage
        {
            public string Path { get; set; }
            public string Description { get; set; }
            public string State { get; set; }
            public List<FakeMessage> Messages { get; set; } = new List<FakeMessage>();
        }

        [TestMethod]
        public void ErrorsAndWarningsAreFlattenedWithAncestorPath()
        {
            var result = new FakeMessage
            {
                Messages =
                {
                    new FakeMessage
                    {
                        Path = "PLC_1", State = "Error",
                        Messages =
                        {
                            new FakeMessage
                            {
                                Path = "Program blocks", State = "Error",
                                Messages =
                                {
                                    new FakeMessage
                                    {
                                        Path = "FB3", State = "Error",
                                        Messages =
                                        {
                                            new FakeMessage { Description = "Network 2: operand missing", State = "Error" },
                                            new FakeMessage { Description = "Block compiled", State = "Success" }
                                        }
                                    },
                                    new FakeMessage { Path = "FC1", Description = "Unused variable", State = "Warning" }
                                }
                            }
                        }
                    }
                }
            };

            var messages = TiaOpennessProjectOperations.FlattenCompilerMessages(result, includeInfo: false, maxMessages: 10);
            var json = JsonSerializer.Serialize(messages);
            Assert.AreEqual(2, messages.Count, json);
            StringAssert.Contains(json, "\"path\":\"PLC_1 \\u003E Program blocks \\u003E FB3\"");
            StringAssert.Contains(json, "Network 2: operand missing");
            StringAssert.Contains(json, "Unused variable");

            Assert.AreEqual(3, TiaOpennessProjectOperations.FlattenCompilerMessages(result, includeInfo: true, maxMessages: 10).Count);
            Assert.AreEqual(1, TiaOpennessProjectOperations.FlattenCompilerMessages(result, includeInfo: false, maxMessages: 1).Count);
        }
    }
}
