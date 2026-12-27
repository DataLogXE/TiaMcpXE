// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Argument handling of TiaSafetyValidation, safetyPrint and the central users that needs no TIA Portal.</summary>
    [TestClass]
    public sealed class SafetyValidationOperationsTests
    {
        [TestMethod]
        public void ConditionValuesKeepTheirType()
        {
            Assert.AreEqual(true, TiaOpennessSafetyValidationOperations.ParseConditionValue(" TRUE "));
            Assert.AreEqual(false, TiaOpennessSafetyValidationOperations.ParseConditionValue("false"));
            Assert.AreEqual(12, TiaOpennessSafetyValidationOperations.ParseConditionValue("12"));
            Assert.AreEqual(1.5, TiaOpennessSafetyValidationOperations.ParseConditionValue("1.5"));
            StringAssert.Contains(
                Assert.ThrowsException<ArgumentException>(() => TiaOpennessSafetyValidationOperations.ParseConditionValue("on")).Message, "NotRelevant");
        }

        [TestMethod]
        public void CopySourceIsSplitIntoGroupAndTest()
        {
            TiaOpennessSafetyValidationOperations.SplitPath("Line1/Press/Test A", out var group, out var name);
            Assert.AreEqual("Line1/Press", group);
            Assert.AreEqual("Test A", name);
            TiaOpennessSafetyValidationOperations.SplitPath("Test A", out group, out name);
            Assert.IsNull(group);
            Assert.AreEqual("Test A", name);
        }

        [TestMethod]
        public void EveryOperationNeedsV21()
        {
            var tool = McpToolRegistry.Tools.Single(t => t.Name == "TiaSafetyValidation");
            var feature = TiaVersionCapabilities.Features.Single(f => f.Id == "safetyValidationAssistant");
            Assert.AreEqual(21, feature.Since);
            CollectionAssert.AreEquivalent(tool.Operations.Select(o => o.BridgeMethod).ToArray(), feature.Methods.ToArray());
        }

        [TestMethod]
        public void SafetyPrinterFollowsTheFileType()
        {
            Assert.AreEqual("MicrosoftPrintToPdf", TiaOpennessSafetyAdministrationOperations.SafetyPrinterFor(".PDF"));
            Assert.AreEqual("MicrosoftXpsDocumentWriter", TiaOpennessSafetyAdministrationOperations.SafetyPrinterFor(".xps"));
            Assert.AreEqual("MicrosoftXpsDocumentWriter", TiaOpennessSafetyAdministrationOperations.SafetyPrinterFor(".oxps"));
            foreach (var extension in new[] { ".doc", "", null })
            {
                Assert.ThrowsException<ArgumentException>(() => TiaOpennessSafetyAdministrationOperations.SafetyPrinterFor(extension));
            }
        }

        [TestMethod]
        public void CentralTypeIsUserUnlessGroupIsNamed()
        {
            Assert.IsFalse(TiaOpennessUmacOperations.IsCentralGroup(null));
            Assert.IsFalse(TiaOpennessUmacOperations.IsCentralGroup("User"));
            Assert.IsTrue(TiaOpennessUmacOperations.IsCentralGroup(" GROUP "));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessUmacOperations.IsCentralGroup("role"));
        }
    }
}
