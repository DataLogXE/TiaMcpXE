// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class HmiUnifiedRuntimeSettingsTests
    {
        [TestMethod]
        public void ScopeCatalogContainsAllDocumentedScopes()
        {
            CollectionAssert.AreEquivalent(
                HmiRuntimeSettingScopeCatalog.AllScopes,
                new[]
                {
                    "root", "opcUa", "maxLogin", "processDiagnostics",
                    "reporting", "upss", "unifiedTag", "telemetry"
                });
        }

        [TestMethod]
        public void ScopeCatalogWritePropertiesAreSubsetOfReadProperties()
        {
            foreach (var scope in HmiRuntimeSettingScopeCatalog.AllScopes)
            {
                Assert.IsTrue(HmiRuntimeSettingScopeCatalog.TryGetScope(scope, out var definition));
                Assert.IsTrue(definition.ReadProperties.Length > 0 || definition.DynamicAttributes,
                    "Scope '" + scope + "' should expose read properties or dynamic attributes.");

                foreach (var writeProp in definition.WriteProperties)
                {
                    Assert.IsTrue(
                        definition.ReadProperties.Any(r =>
                            string.Equals(r, writeProp, StringComparison.OrdinalIgnoreCase))
                        || definition.DynamicAttributes,
                        "Write property '" + writeProp + "' on scope '" + scope + "' should be readable.");
                }
            }
        }

        [TestMethod]
        public void UnknownScopeIsRejectedByCatalog()
        {
            Assert.IsFalse(HmiRuntimeSettingScopeCatalog.TryGetScope("invalid", out _));
        }

        [TestMethod]
        public void OperateAsOpcServerIsDeprecatedOnRoot()
        {
            Assert.IsTrue(HmiRuntimeSettingScopeCatalog.IsDeprecatedRootWriteProperty("OperateAsOpcServer"));
            Assert.IsFalse(HmiRuntimeSettingScopeCatalog.IsDeprecatedRootWriteProperty("StartScreen"));
        }

        [TestMethod]
        public void LanguageAndFontWriteWhitelistMatchesPlan()
        {
            CollectionAssert.AreEquivalent(
                HmiRuntimeSettingScopeCatalog.LanguageAndFontWriteProperties,
                new[] { "Enable", "EnableForLogging" });
        }

        [TestMethod]
        public void McpRegistryExposesRuntimeSettingOperations()
        {
            Assert.IsTrue(McpToolRegistry.TryResolveBridgeMethod(
                "TiaHmiUnified",
                Args("get", "runtimeSetting"),
                out var getMethod,
                out _));
            Assert.AreEqual("tia.project.hmi_unified.runtime_setting.get", getMethod);

            Assert.IsTrue(McpToolRegistry.TryResolveBridgeMethod(
                "TiaHmiUnified",
                Args("set", "languageAndFont", index: "0", attribute: "EnableForLogging", value: "true"),
                out var setMethod,
                out _));
            Assert.AreEqual("tia.project.hmi_unified.language_and_font.set", setMethod);
        }

        private static System.Collections.Generic.Dictionary<string, string> Args(
            string operation,
            string objectKind,
            string index = null,
            string attribute = null,
            string value = null)
        {
            var dict = new System.Collections.Generic.Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["operation"] = operation,
                ["objectKind"] = objectKind,
                ["path"] = "MyTestProject",
                ["device"] = "HmiDevice"
            };
            if (index != null)
            {
                dict["index"] = index;
            }

            if (attribute != null)
            {
                dict["attribute"] = attribute;
            }

            if (value != null)
            {
                dict["value"] = value;
            }

            return dict;
        }
    }
}
