// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class McpArgumentValidatorTests
    {
        private static McpToolOperation Resolve(string tool, string operation, string objectKind = null)
        {
            var args = new Dictionary<string, string> { [McpToolRegistry.OperationKey] = operation };
            if (objectKind != null)
            {
                args[McpToolRegistry.ObjectKindKey] = objectKind;
            }

            Assert.IsTrue(McpToolRegistry.TryResolveOperation(tool, args, out _, out var op, out var error), error);
            return op;
        }

        [TestMethod]
        public void UnknownArgumentIsRejectedWithSuggestionAndValidNames()
        {
            // Compile instead of compileAfter was ignored silently.
            var op = Resolve("TiaPlcSoftware", "documentWrite", "block");
            var error = McpArgumentValidator.CheckUnknownArguments("TiaPlcSoftware", op, new[] { "source", "compile" });
            Assert.IsNotNull(error);
            Assert.AreEqual(McpErrorCodes.InvalidArgument, error.Code);
            StringAssert.Contains(error.Message, "'compile' (did you mean 'compileAfter'?)");
            StringAssert.Contains(error.Message, "nothing was changed");
            StringAssert.Contains(error.Hint, "compileAfter");
            StringAssert.Contains(error.Hint, "topic=documentWrite");
        }

        [TestMethod]
        public void StarNameFilterSelectsEverything()
        {
            // NameFilter "*" is a substring match and returned count 0.
            var star = new Dictionary<string, string> { ["nameFilter"] = " * " };
            Assert.IsTrue(McpArgumentValidator.NormalizeNameFilter(star));
            Assert.IsFalse(star.ContainsKey("nameFilter"));

            var wrapped = new Dictionary<string, string> { ["nameFilter"] = "*Log*" };
            Assert.IsTrue(McpArgumentValidator.NormalizeNameFilter(wrapped));
            Assert.AreEqual("Log", wrapped["nameFilter"]);

            var plain = new Dictionary<string, string> { ["nameFilter"] = "Pump*Level" };
            Assert.IsFalse(McpArgumentValidator.NormalizeNameFilter(plain));
            Assert.AreEqual("Pump*Level", plain["nameFilter"]);
        }

        [TestMethod]
        public void StarNameFilterStaysForGetWhichRequiresASelection()
        {
            // TiaPlcSoftware(get) with only nameFilter "*" lost the filter and then failed for the missing selection.
            foreach (var kind in new[] { "block", "tagTable", "type" })
            {
                var method = Resolve("TiaPlcSoftware", "get", kind).BridgeMethod;
                var star = new Dictionary<string, string> { ["nameFilter"] = " ** " };
                McpArgumentValidator.NormalizeNameFilter(star, method);
                Assert.AreEqual("*", star["nameFilter"], kind);

                var partial = new Dictionary<string, string> { ["nameFilter"] = "*Log*" };
                McpArgumentValidator.NormalizeNameFilter(partial, method);
                Assert.AreEqual("Log", partial["nameFilter"], kind);

                var empty = new Dictionary<string, string> { ["nameFilter"] = " " };
                McpArgumentValidator.NormalizeNameFilter(empty, method);
                Assert.IsFalse(empty.TryGetValue("nameFilter", out var rest) && !string.IsNullOrWhiteSpace(rest), kind);
            }

            var list = new Dictionary<string, string> { ["nameFilter"] = "*" };
            McpArgumentValidator.NormalizeNameFilter(list, Resolve("TiaPlcSoftware", "list", "tagTable").BridgeMethod);
            Assert.IsFalse(list.ContainsKey("nameFilter"));
        }

        [TestMethod]
        public void GetWithoutAnySelectionIsStillAnError()
        {
            var error = Assert.ThrowsException<ArgumentException>(() => TiaOpennessPlcSoftwareOperations.GetPlcObject(
                null, null, null, null, "tagTable", null, null, null, null, true, false, null, null, null, false));
            StringAssert.Contains(error.Message, "args.nameFilter");
        }

        [TestMethod]
        public void DocumentedArgumentsPass()
        {
            var op = Resolve("TiaPlcSoftware", "documentWrite", "block");
            Assert.IsNull(McpArgumentValidator.CheckUnknownArguments("TiaPlcSoftware", op, new[] { "path", "device", "source", "compileAfter" }));
        }

        [TestMethod]
        public void SuggestionsCoverCaseAliasesAndTypos()
        {
            var valid = new[] { "nameFilter", "groupPath", "deviceItemPath", "includeTexts" };
            Assert.AreEqual("nameFilter", McpArgumentValidator.Suggest("filter", valid));
            Assert.AreEqual("groupPath", McpArgumentValidator.Suggest("group", valid));
            Assert.AreEqual("groupPath", McpArgumentValidator.Suggest("GroupPath", valid));
            Assert.AreEqual("includeTexts", McpArgumentValidator.Suggest("includeText", valid));
            Assert.IsNull(McpArgumentValidator.Suggest("xyz", valid));
        }

        [TestMethod]
        public void SynonymsModelsUsedInTheLiveTestAreSuggested()
        {
            // Live test: itemBindTag with item/attribute, TiaInstance(start) with timeoutMs.
            var bind = Resolve("TiaHmiUnified", "itemBindTag", "screen");
            var error = McpArgumentValidator.CheckUnknownArguments("TiaHmiUnified", bind, new[] { "device", "screenName", "item", "attribute", "tagName" });
            StringAssert.Contains(error.Message, "'item' (did you mean 'name'?)");
            StringAssert.Contains(error.Message, "'attribute' (did you mean 'propertyName'?)");

            var start = Resolve("TiaInstance", "start");
            StringAssert.Contains(
                McpArgumentValidator.CheckUnknownArguments("TiaInstance", start, new[] { "timeoutMs" }).Message,
                "did you mean 'waitMs'?");
        }

        [TestMethod]
        public void MissingRequiredArgumentsAreReportedWithTheirMeaning()
        {
            var op = Resolve("TiaNetwork", "hmiConnectionIntegrate");
            var error = McpArgumentValidator.CheckMissingRequiredArguments(
                "TiaNetwork", op, new Dictionary<string, string> { ["hmiDevice"] = "HMI_1", ["plcDevice"] = " " });
            Assert.IsNotNull(error);
            Assert.AreEqual(McpErrorCodes.InvalidArgument, error.Code);
            StringAssert.Contains(error.Message, "required argument 'plcDevice'");
            StringAssert.Contains(error.Hint, "topic=hmiConnectionIntegrate");
            Assert.IsNull(McpArgumentValidator.CheckMissingRequiredArguments(
                "TiaNetwork", op, new Dictionary<string, string> { ["hmiDevice"] = "HMI_1", ["plcDevice"] = "PLC_1" }),
                "connectionName is optional (default HMI_Connection_n).");
        }

        [TestMethod]
        public void AnEmptyValueIsGivenButAnAbsentOneIsMissing()
        {
            var op = Resolve("TiaHmiUnified", "partSet", "screen");
            var args = new Dictionary<string, string>
            {
                ["device"] = "HMI_1",
                ["screenName"] = "Screen_1",
                ["partPath"] = "Interface/ParaChanged",
                ["attribute"] = "Value",
                ["value"] = ""
            };
            Assert.IsNull(McpArgumentValidator.CheckMissingRequiredArguments("TiaHmiUnified", op, args), "value \"\" empties a string.");
            args.Remove("value");
            StringAssert.Contains(McpArgumentValidator.CheckMissingRequiredArguments("TiaHmiUnified", op, args).Message, "required argument 'value'");
            args["value"] = "x";
            args["attribute"] = " ";
            StringAssert.Contains(McpArgumentValidator.CheckMissingRequiredArguments("TiaHmiUnified", op, args).Message, "required argument 'attribute'");
        }

        [TestMethod]
        public void IoSystemNameIsOptionalOnCreate()
        {
            var op = Resolve("TiaNetworkIoSystem", "create");
            Assert.IsNull(McpArgumentValidator.CheckMissingRequiredArguments(
                "TiaNetworkIoSystem", op, new Dictionary<string, string> { ["device"] = "PLC_1", ["deviceItemPath"] = "PLC_1/PROFINET interface_1" }));
        }
    }
}
