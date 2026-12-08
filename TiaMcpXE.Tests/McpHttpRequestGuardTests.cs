// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class McpHttpRequestGuardTests
    {
        private const string LocalHost = "127.0.0.1:47124";

        [TestMethod]
        public void McpClientWithoutOriginAndJsonBodyIsAllowed()
        {
            Assert.IsNull(McpHttpRequestGuard.Check("POST", null, LocalHost, "application/json", out var status));
            Assert.AreEqual(0, status);
            Assert.IsNull(McpHttpRequestGuard.Check("POST", "", LocalHost, "application/json; charset=utf-8", out _));
            Assert.IsNull(McpHttpRequestGuard.Check("GET", null, LocalHost, null, out _));
        }

        [DataTestMethod]
        [DataRow("http://127.0.0.1:6274")]
        [DataRow("http://localhost:6274")]
        [DataRow("https://LOCALHOST")]
        [DataRow("http://[::1]:6274")]
        public void LoopbackOriginsAreAllowed(string origin)
        {
            Assert.IsNull(McpHttpRequestGuard.Check("POST", origin, LocalHost, "application/json", out _));
        }

        [DataTestMethod]
        [DataRow("https://evil.example")]
        [DataRow("http://127.0.0.1.evil.example")]
        [DataRow("http://192.0.2.10")]
        [DataRow("null")]
        [DataRow("file://")]
        public void ForeignOriginsAreRefused(string origin)
        {
            Assert.IsNotNull(McpHttpRequestGuard.Check("POST", origin, LocalHost, "application/json", out var status));
            Assert.AreEqual(McpHttpRequestGuard.ForbiddenStatus, status);
            Assert.IsNotNull(McpHttpRequestGuard.Check("GET", origin, LocalHost, null, out _));
        }

        [DataTestMethod]
        [DataRow("evil.example:47124")]
        [DataRow("192.0.2.10:47124")]
        [DataRow("")]
        [DataRow(null)]
        public void ForeignHostsAreRefused(string host)
        {
            Assert.IsNotNull(McpHttpRequestGuard.Check("POST", null, host, "application/json", out var status));
            Assert.AreEqual(McpHttpRequestGuard.ForbiddenStatus, status);
        }

        [DataTestMethod]
        [DataRow("text/plain")]
        [DataRow("application/x-www-form-urlencoded")]
        [DataRow("multipart/form-data; boundary=x")]
        [DataRow("application/jsonp")]
        [DataRow(null)]
        public void NonJsonPostIsRefused(string contentType)
        {
            Assert.IsNotNull(McpHttpRequestGuard.Check("POST", null, LocalHost, contentType, out var status));
            Assert.AreEqual(McpHttpRequestGuard.UnsupportedMediaTypeStatus, status);
        }

        [TestMethod]
        public void LocalhostAndIpv6HostHeadersAreAllowed()
        {
            Assert.IsNull(McpHttpRequestGuard.Check("POST", null, "localhost:47124", "application/json", out _));
            Assert.IsNull(McpHttpRequestGuard.Check("POST", null, "[::1]:47124", "application/json", out _));
        }
    }
}
