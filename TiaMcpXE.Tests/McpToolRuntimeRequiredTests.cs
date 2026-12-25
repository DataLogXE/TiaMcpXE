// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Ensures registry <c>required</c> keys cover runtime-mandatory arguments for high-risk operations.
    /// </summary>
    [TestClass]
    public sealed class McpToolRuntimeRequiredTests
    {
        private static readonly (string Tool, string Operation, string ObjectKind, string[] RuntimeRequired)[] Expectations =
        {
            ("TiaLibrary", "get", null, new[] { "library" }),
            ("TiaLibraryContent", "typesList", null, new[] { "library" }),
            ("TiaLibraryContent", "typeGet", null, new[] { "library", "typeName" }),
            ("TiaLibraryContent", "typeExport", null, new[] { "library", "targetPath", "typeName" }),
            ("TiaLibraryContent", "harmonize", null, new[] { "path", "library" }),
            ("TiaLibraryContent", "compare", null, new[] { "path", "library" }),
            ("TiaLibraryContent", "typeCreateFromDocument", null, new[] { "library", "documentDirectory", "fileNameWithoutExtension" }),
            ("TiaLibraryContent", "masterCopyCreateFromDevice", null, new[] { "library", "path", "device" }),
            ("TiaProjectLibrary", "typeExport", null, new[] { "targetPath", "typeName" }),
            ("TiaProjectLibrary", "instancesList", null, new[] { "typeName" }),
            ("TiaProjectLibrary", "typeCreateFromVersion", null, new[] { "typeName" }),
            ("TiaDevice", "rename", null, new[] { "device" }),
            ("TiaPlcSoftware", "list", "block", new[] { "objectKind" }),
            ("TiaHmiUnified", "list", "screen", new[] { "device", "objectKind" }),
            ("TiaHmiUnified", "itemCreate", "screen", new[] { "device", "screenName", "name", "itemType", "objectKind" }),
            ("TiaHmiUnified", "itemSet", "screen", new[] { "device", "screenName", "objectKind" }), // name or names/wildcard
            ("TiaHmiUnified", "itemBindTag", "screen", new[] { "device", "screenName", "tagName", "objectKind" }), // name or names/wildcard
            ("TiaHmiUnified", "itemEventCreate", "screen", new[] { "device", "screenName", "eventType", "objectKind" }),
            ("TiaHmiUnified", "set", "discreteAlarm", new[] { "device", "name", "objectKind" }),
            ("TiaHmiUnified", "set", "tag", new[] { "device", "name", "objectKind" }),
            ("TiaHmiUnified", "exportXml", "tagTable", new[] { "device", "name", "exportDir", "objectKind" }),
            ("TiaHmiUnified", "importXml", "tagTable", new[] { "device", "name", "importDir", "objectKind" }),
            ("TiaHmiUnified", "exportXml", "screen", new[] { "device", "name", "exportDir", "objectKind" }),
            ("TiaHmiUnified", "importXml", "screen", new[] { "device", "name", "importDir", "objectKind" }),
            ("TiaHmiUnified", "list", "connection", new[] { "device", "objectKind" }),
            ("TiaHmiUnified", "create", "connection", new[] { "device", "name", "objectKind" }),
            ("TiaHmiUnified", "get", "connection", new[] { "device", "name", "objectKind" }),
            ("TiaHmiUnified", "set", "connection", new[] { "device", "name", "attribute", "value", "objectKind" }),
            ("TiaHmiUnified", "delete", "connection", new[] { "device", "name", "objectKind" }),
            ("TiaHmiUnified", "validate", "connection", new[] { "device", "name", "objectKind" }),
            ("TiaHmiUnified", "crossReferenceList", "connection", new[] { "device", "name", "objectKind" }),
            ("TiaHmiUnified", "export", "connection", new[] { "device", "name", "targetPath", "objectKind" }),
            ("TiaHmiUnified", "import", "connection", new[] { "device", "sourcePath", "objectKind" }),
            ("TiaHmiUnified", "get", "runtimeSetting", new[] { "device", "objectKind" }),
            ("TiaHmiUnified", "set", "runtimeSetting", new[] { "device", "scope", "attribute", "value", "objectKind" }),
            ("TiaHmiUnified", "list", "languageAndFont", new[] { "device", "objectKind" }),
            ("TiaHmiUnified", "set", "languageAndFont", new[] { "device", "attribute", "value", "objectKind" }),
            ("TiaNetwork", "interfacesDiscover", null, new[] { "device" }),
            ("TiaNetwork", "hmiConnectionIntegrate", null, new[] { "hmiDevice", "plcDevice" }),
            ("TiaNetwork", "hmiConnectionManagementDiscover", null, new[] { "hmiDevice" }),
            ("TiaNetworkProvision", "preview", null, new[] { "controllerDevice", "controllerDeviceItemPath" }),
            ("TiaNetworkProvision", "apply", null, new[] { "controllerDevice", "controllerDeviceItemPath" }),
            ("TiaNetworkProvision", "status", null, Array.Empty<string>()),
            ("TiaNetworkProvision", "setPnDeviceNumbers", null, Array.Empty<string>()),
            ("TiaProjectSecurity", "plcCertificateImport", null, new[] { "device", "certificatePath" }),
            ("TiaProjectSecurity", "plcCertificateExport", null, new[] { "device", "certificateId", "targetPath" }),
            ("TiaProjectSecurity", "plcCertificateDelete", null, new[] { "device", "certificateId" }),
            ("TiaProjectSecurity", "webserverCertificateAssign", null, new[] { "device", "certificateId" }),
        };

        [TestMethod]
        public void RuntimeMandatoryKeysAreDocumentedAsRequired()
        {
            var tools = McpToolRegistry.Tools.ToDictionary(t => t.Name, t => t, StringComparer.OrdinalIgnoreCase);
            var offenders = new List<string>();

            foreach (var (toolName, operation, objectKind, runtimeRequired) in Expectations)
            {
                if (!tools.TryGetValue(toolName, out var tool))
                {
                    offenders.Add("Unknown tool in expectations: " + toolName);
                    continue;
                }

                var op = tool.Operations.FirstOrDefault(o =>
                    string.Equals(o.Operation, operation, StringComparison.OrdinalIgnoreCase)
                    && string.Equals(o.ObjectKind ?? string.Empty, objectKind ?? string.Empty, StringComparison.OrdinalIgnoreCase));
                if (op == null)
                {
                    offenders.Add(toolName + "(" + operation + "): operation not found in registry");
                    continue;
                }

                var documented = new HashSet<string>(op.Required, StringComparer.OrdinalIgnoreCase);
                if (objectKind != null && !documented.Contains("objectKind"))
                {
                    documented.Add("objectKind");
                }

                foreach (var key in runtimeRequired)
                {
                    if (!documented.Contains(key))
                    {
                        offenders.Add(toolName + "(" + operation + "): missing required '" + key + "' in registry");
                    }
                }
            }

            Assert.AreEqual(0, offenders.Count, string.Join("; ", offenders));
        }

        [TestMethod]
        public void ProjectKeyIsOptionalExceptForOpenCloseAndGlobalLibraries()
        {
            foreach (var tool in McpToolRegistry.Tools)
            {
                foreach (var op in tool.Operations.Where(o => o.Parameters.Any(p => p.Name == "path")))
                {
                    var keepsPath = tool.Name == "TiaLibrary"
                        || tool.Name == "TiaLibraryContent"
                        || tool.Name == "TiaStep7Project"
                        || (tool.Name == "TiaProject" && (op.Operation == "open" || op.Operation == "close"));
                    Assert.AreEqual(
                        keepsPath,
                        op.Required.Contains("path"),
                        tool.Name + "(" + op.Operation + "): path must " + (keepsPath ? string.Empty : "not ") + "be required.");
                }
            }
        }

        [TestMethod]
        public void PlcSoftwareDeviceIsOptional()
        {
            var plc = McpToolRegistry.Tools.Single(t => t.Name == "TiaPlcSoftware");
            Assert.IsFalse(plc.Operations.Any(o => o.Required.Contains("device")));
        }
    }
}
