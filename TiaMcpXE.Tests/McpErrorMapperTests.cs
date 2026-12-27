// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class McpErrorMapperTests
    {
        [DataTestMethod]
        [DataRow("This function is not supported in online mode.", "ONLINE_MODE")]
        [DataRow("Diese Funktion wird im Online-Modus nicht unterstützt.", "ONLINE_MODE")]
        [DataRow("The block is not consistent.", "NOT_CONSISTENT")]
        [DataRow("Der Baustein ist inkonsistent.", "NOT_CONSISTENT")]
        [DataRow("The export cannot be made because the file 'C:\\x' already exists.", "ALREADY_EXISTS")]
        [DataRow("Die Datei existiert bereits.", "ALREADY_EXISTS")]
        [DataRow("The composition already contains an object with the same values for the identifier(s) 'Name'.", "ALREADY_EXISTS")]
        [DataRow("Object is know-how protected.", "KNOW_HOW_PROTECTED")]
        [DataRow("block not found: X", "NOT_FOUND")]
        [DataRow("Objekt nicht gefunden", "NOT_FOUND")]
        [DataRow("Master copy not in project library: X", "NOT_FOUND")]
        [DataRow("Some unrelated failure", null)]
        public void MessageKeywordsMapToCodes(string message, string expected)
        {
            Assert.AreEqual(expected, McpErrorMapper.MapMessage(message));
        }

        [TestMethod]
        public void ProjectOpenInAnotherTiaProcessIsProjectInUse()
        {
            // Text of TIA Portal V21 (English UI) as TIA Portal reports it.
            var error = McpErrorMapper.Map(new InvalidOperationException("The project/library C:\\Temp\\A.ap21 cannot be accessed. It has already been opened by user Operator on computer PC1."), "TiaProject", "open");
            Assert.AreEqual(McpErrorCodes.ProjectInUse, error.Code);
            StringAssert.Contains(error.Hint, "TiaInstance(list)");
        }

        [TestMethod]
        public void TargetInvocationIsUnwrappedBeforeMapping()
        {
            var wrapped = new TargetInvocationException(new InvalidOperationException("This function is not supported in online mode."));
            var error = McpErrorMapper.Map(wrapped, "TiaPlcSoftware", "export");
            Assert.AreEqual(McpErrorCodes.OnlineMode, error.Code);
            Assert.AreEqual("This function is not supported in online mode.", error.Message);
            Assert.AreEqual("InvalidOperationException", error.ExceptionType);
            Assert.IsNotNull(error.Hint);
        }

        [TestMethod]
        public void TiaMcpExceptionKeepsCodeHintAndDetails()
        {
            var error = McpErrorMapper.Map(new TiaMcpException("AMBIGUOUS_DEVICE", "Two PLCs.", "Pass device.", null, new { candidates = new[] { "a", "b" } }));
            Assert.AreEqual("AMBIGUOUS_DEVICE", error.Code);
            Assert.AreEqual("Pass device.", error.Hint);
            Assert.IsNotNull(error.Details);
            Assert.IsNull(error.ExceptionType);
        }

        [TestMethod]
        public void TiaMcpExceptionWithoutHintGetsStaticHint()
        {
            var error = McpErrorMapper.Map(new TiaMcpException(McpErrorCodes.NotConsistent, "x is not consistent."));
            StringAssert.Contains(error.Hint, "TiaPlcSoftware(compile)");
        }

        [TestMethod]
        public void ArgumentErrorsPointToHelp()
        {
            var error = McpErrorMapper.Map(new ArgumentException("args.name is required."), "TiaPlcSoftware", "export");
            Assert.AreEqual(McpErrorCodes.InvalidArgument, error.Code);
            StringAssert.Contains(error.Hint, "TiaPlcSoftware with operation help and topic=export");
        }

        [TestMethod]
        public void LegacyCodePrefixOfInvocationExceptionIsKept()
        {
            var error = McpErrorMapper.Map(new McpToolInvocationException("NOT_CONNECTED: Bridge is not connected."));
            Assert.AreEqual("NOT_CONNECTED", error.Code);
            Assert.AreEqual("Bridge is not connected.", error.Message);
        }

        [TestMethod]
        public void SessionLossIsDetected()
        {
            Assert.AreEqual(McpErrorCodes.SessionLost, McpErrorMapper.Map(new COMException("RPC server unavailable", unchecked((int)0x800706BA))).Code);
            Assert.AreEqual(McpErrorCodes.SessionLost, McpErrorMapper.Map(new InvalidComObjectException("detached")).Code);
            Assert.IsFalse(TiaOpennessExceptionClassifier.IsSessionLoss(new InvalidOperationException("x")));
        }

        /// <summary>Same simple name as the Openness type; the classifier matches by name.</summary>
        private sealed class EngineeringObjectDisposedException : Exception
        {
            public EngineeringObjectDisposedException(string message)
                : base(message)
            {
            }
        }

        [TestMethod]
        public void DisposedObjectIsRecoverableNotSessionLoss()
        {
            var ex = new System.Reflection.TargetInvocationException(new EngineeringObjectDisposedException("Access to a disposed object."));

            Assert.IsFalse(TiaOpennessExceptionClassifier.IsSessionLoss(ex));
            Assert.IsTrue(TiaOpennessExceptionClassifier.IsObjectDisposed(ex));
            var error = McpErrorMapper.Map(ex);
            Assert.AreEqual(McpErrorCodes.NotFound, error.Code);
            StringAssert.Contains(error.Hint, "still connected");
        }

        [DataTestMethod]
        [DataRow("Access to a disposed object of type 'Siemens.Engineering.TiaPortal' is not possible.")]
        [DataRow("Access to a disposed object of type 'Siemens.Engineering.Compiler.CompileProvider' is not possible.\n\n"
            + "System.Runtime.Remoting.RemotingException : TIA Portal cannot be accessed because it has either been killed or is no longer running.")]
        [DataRow("Access to a disposed object of type 'Siemens.Engineering.Project' is not possible.\n\n"
            + "TIA Portal has either been disposed or stopped running.")]
        public void EndedPortalIsSessionLoss(string message)
        {
            var ex = new System.Reflection.TargetInvocationException(new EngineeringObjectDisposedException(message));

            Assert.IsTrue(TiaOpennessExceptionClassifier.IsSessionLoss(ex));
            Assert.AreEqual(McpErrorCodes.SessionLost, McpErrorMapper.Map(ex).Code);
        }

        [TestMethod]
        public void FileErrorsAndUnknownErrors()
        {
            Assert.AreEqual(McpErrorCodes.NotFound, McpErrorMapper.Map(new FileNotFoundException("missing", "a.xml")).Code);
            Assert.AreEqual(McpErrorCodes.InternalError, McpErrorMapper.Map(new InvalidOperationException("boom")).Code);
            Assert.AreEqual(McpErrorCodes.Cancelled, McpErrorMapper.Map(new OperationCanceledException()).Code);
        }

        [TestMethod]
        public void DeviceCreateFailureKeepsDetails()
        {
            var error = McpErrorMapper.Map(new DeviceCreateFailureException("Create failed.", "type_not_found", "OrderNumber:X", "typo"));
            Assert.AreEqual("type_not_found", error.Code);
            Assert.IsNotNull(error.Details);
        }

        [TestMethod]
        public void StaticHintsReferenceExistingOperations()
        {
            var reference = new Regex(@"\b(?<tool>Tia[A-Za-z]+)\((?<op>[a-zA-Z]+)\)");
            foreach (var hint in McpErrorMapper.StaticHints.Values)
            {
                foreach (Match m in reference.Matches(hint))
                {
                    var tool = McpToolRegistry.Tools.FirstOrDefault(t => t.Name == m.Groups["tool"].Value);
                    Assert.IsNotNull(tool, "Unknown tool in hint: " + hint);
                    Assert.IsTrue(tool.Operations.Any(o => o.Operation == m.Groups["op"].Value), "Unknown operation in hint: " + hint);
                }
            }
        }

        [TestMethod]
        public async Task BridgeExceptionBecomesIsErrorResultWithCodeAndHint()
        {
            var dispatcher = new McpJsonRpcDispatcher(
                (method, args, ct) => Task.FromException<object>(
                    new TargetInvocationException(new InvalidOperationException("This function is not supported in online mode."))),
                "TiaMcpXE-Test");

            var response = await dispatcher.HandleAsync(
                Request("tools/call", new { name = "TiaPlcSoftware", arguments = new { operation = "export", objectKind = "block", name = "FB1" } }),
                default).ConfigureAwait(false);

            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(response)))
            {
                var result = doc.RootElement.GetProperty("result");
                Assert.IsTrue(result.GetProperty("isError").GetBoolean());
                using (var payload = JsonDocument.Parse(result.GetProperty("content")[0].GetProperty("text").GetString()))
                {
                    var p = payload.RootElement;
                    Assert.AreEqual("ONLINE_MODE", p.GetProperty("errorCode").GetString());
                    Assert.AreEqual("TiaPlcSoftware", p.GetProperty("tool").GetString());
                    Assert.AreEqual("export", p.GetProperty("operation").GetString());
                    Assert.AreEqual("block", p.GetProperty("objectKind").GetString());
                    Assert.IsTrue(p.TryGetProperty("hint", out _));
                }
            }
        }

        [TestMethod]
        public async Task RoutingErrorIsInvalidArgumentAndTextIsReadable()
        {
            var dispatcher = new McpJsonRpcDispatcher((m, a, ct) => Task.FromResult<object>(null), "TiaMcpXE-Test");
            var response = await dispatcher.HandleAsync(
                Request("tools/call", new { name = "TiaProject", arguments = new { operation = "noSuchOp" } }),
                default).ConfigureAwait(false);
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(response)))
            {
                var text = doc.RootElement.GetProperty("result").GetProperty("content")[0].GetProperty("text").GetString();
                StringAssert.Contains(text, "\"errorCode\":\"INVALID_ARGUMENT\"");
                StringAssert.Contains(text, "unknown operation 'noSuchOp'");
            }
        }

        [TestMethod]
        public void ToolTextKeepsNonAsciiUnescaped()
        {
            var envelope = McpJsonRpcDispatcher.BuildToolResult("TiaTest", new { text = "Tank temperature 25 °C ±0.5" });
            using (var doc = JsonDocument.Parse(JsonSerializer.Serialize(envelope)))
            {
                StringAssert.Contains(doc.RootElement.GetProperty("content")[0].GetProperty("text").GetString(), "°C ±0.5");
            }
        }

        private static JsonElement Request(string method, object parameters)
        {
            return JsonSerializer.SerializeToElement(new { jsonrpc = "2.0", id = 1, method, @params = parameters });
        }

        [TestMethod]
        public void WrongPasswordIsPermissionDeniedWithItsOwnHint()
        {
            foreach (var text in new[] { "Wrong Safety Administration Editor password was supplied.", "The password used was rejected." })
            {
                var error = McpErrorMapper.Map(new InvalidOperationException("Error when calling method 'X' of type 'Siemens.Engineering.Y'.\r\n\r\n" + text));
                Assert.AreEqual(McpErrorCodes.PermissionDenied, error.Code);
                Assert.AreEqual(McpErrorMapper.WrongPasswordHint, error.Hint);
            }
        }

        [TestMethod]
        public void WrappedOpennessTextIsNoInternalError()
        {
            var error = McpErrorMapper.Map(new InvalidOperationException(
                "Failed to set 'AcquisitionCycle': Error when calling method 'set_AcquisitionCycle' of type 'Siemens.Engineering.HmiUnified.HmiTags.HmiTag'."));
            Assert.AreEqual(McpErrorCodes.OpennessError, error.Code);
            Assert.AreEqual(McpErrorCodes.NotFound, McpErrorMapper.MapMessage("Master copy not in global library: FB_Motor"));
            Assert.AreEqual(McpErrorCodes.InternalError, McpErrorMapper.Map(new InvalidOperationException("something else")).Code);
        }
    }
}
