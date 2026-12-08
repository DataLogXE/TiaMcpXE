// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class TiaBridgeResultMaterializerTests
    {
        [TestMethod]
        public void Materialize_Primitives_RoundTrips()
        {
            var input = new
            {
                count = 2,
                items = new[] { new { name = "PN/IE_1", type = "Subnet" } }
            };

            var materialized = TiaBridgeResultMaterializer.Materialize(input);
            Assert.IsInstanceOfType(materialized, typeof(JsonElement));

            var json = JsonSerializer.Serialize(materialized);
            StringAssert.Contains(json, "PN/IE_1");
            StringAssert.Contains(json, "\"count\":2");
        }

        [TestMethod]
        public void Materialize_ThreadAffinedObject_DoesNotThrowOffSta()
        {
            using (var sta = new TiaOpennessStaThread())
            {
                var materialized = sta.RunAsync(
                    () => TiaBridgeResultMaterializer.Materialize(
                        new
                        {
                            items = new[] { new ThreadAffinedPayload() }
                        })).GetAwaiter().GetResult();

                Assert.IsInstanceOfType(materialized, typeof(JsonElement));

                Task.Run(() => JsonSerializer.Serialize(materialized)).GetAwaiter().GetResult();
            }
        }

        [TestMethod]
        public void Materialize_Null_ReturnsNull()
        {
            Assert.IsNull(TiaBridgeResultMaterializer.Materialize(null));
        }

        private sealed class ThreadAffinedPayload
        {
            private readonly int _threadId = Thread.CurrentThread.ManagedThreadId;

            public int Value =>
                _threadId == Thread.CurrentThread.ManagedThreadId
                    ? 42
                    : throw new InvalidOperationException("Cross-thread operation is not valid in Openness within STA.");
        }
    }
}
