// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// The connection operations reach into Openness by reflection because the Unified result shapes for
    /// Validate, cross references, and Export/Import are not documented. These tests exercise that
    /// reflection against stand-in types, so the defensive paths are covered without an installed TIA Portal.
    /// </summary>
    [TestClass]
    public sealed class HmiUnifiedConnectionReflectionTests
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Static;

        private static object Invoke(string methodName, params object[] arguments)
        {
            var method = typeof(TiaOpennessHmiUnifiedOperations)
                .GetMethods(Private)
                .Single(m => string.Equals(m.Name, methodName, StringComparison.Ordinal));
            try
            {
                return method.Invoke(null, arguments);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw ex.InnerException;
            }
        }

        [TestMethod]
        public void ResolveConnectionXmlFileUsesTargetFileVerbatim()
        {
            var file = (FileInfo)Invoke(
                "ResolveConnectionXmlFile", Path.Combine(Path.GetTempPath(), "conn.xml"), "Connection_1");
            Assert.AreEqual("conn.xml", file.Name);
        }

        [TestMethod]
        public void ResolveConnectionXmlFileDerivesFileNameForDirectories()
        {
            var file = (FileInfo)Invoke("ResolveConnectionXmlFile", Path.GetTempPath(), "Connection_1");
            Assert.AreEqual("Connection_1.xml", file.Name);
        }

        [TestMethod]
        public void ResolveConnectionXmlFileSanitizesInvalidNameCharacters()
        {
            var file = (FileInfo)Invoke("ResolveConnectionXmlFile", Path.GetTempPath(), "HMI:PLC/1");
            Assert.AreEqual("HMI_PLC_1.xml", file.Name);
        }

        [TestMethod]
        public void FindFileInfoMethodPrefersTheOverloadWithOptions()
        {
            var method = (MethodInfo)Invoke("FindFileInfoMethod", new StubExportTarget(), "Export");
            Assert.IsNotNull(method);
            Assert.AreEqual(2, method.GetParameters().Length);
        }

        [TestMethod]
        public void FindFileInfoMethodReturnsNullWhenOpennessLacksTheMethod()
        {
            Assert.IsNull(Invoke("FindFileInfoMethod", new StubWithoutExport(), "Export"));
        }

        [TestMethod]
        public void BuildFileInfoArgumentsFillsTheOptionsEnumFromTheMode()
        {
            var method = (MethodInfo)Invoke("FindFileInfoMethod", new StubExportTarget(), "Export");
            var file = new FileInfo(Path.Combine(Path.GetTempPath(), "conn.xml"));
            var arguments = (object[])Invoke(
                "BuildFileInfoArguments", method, file, null, new StubExportTarget(), "WithReadOnly", true);

            Assert.AreEqual(2, arguments.Length);
            Assert.AreSame(file, arguments[0]);
            Assert.AreEqual(StubExportOptions.WithReadOnly, arguments[1]);
        }

        [TestMethod]
        public void ExportDefaultsToWithDefaultsAndImportToOverride()
        {
            Assert.AreEqual(
                StubExportOptions.WithDefaults,
                Invoke("ResolveExportImportOptionValue", typeof(StubExportOptions), null, true));
            Assert.AreEqual(
                StubImportOptions.Override,
                Invoke("ResolveExportImportOptionValue", typeof(StubImportOptions), null, false));
        }

        [TestMethod]
        public void UnknownModeReportsTheAllowedEnumNames()
        {
            var error = Assert.ThrowsException<ArgumentException>(
                () => Invoke("ResolveExportImportOptionValue", typeof(StubExportOptions), "Nope", true));
            StringAssert.Contains(error.Message, "WithDefaults");
            StringAssert.Contains(error.Message, "WithReadOnly");
        }

        [TestMethod]
        public void ValidationErrorsAndWarningsAreReadSeparately()
        {
            var (errors, warnings) = TiaOpennessHmiUnifiedOperations.ReadValidationLists(new StubValidationResult());
            CollectionAssert.AreEqual(new[] { "address invalid", "driver unknown" }, errors);
            CollectionAssert.AreEqual(new[] { "driver deprecated" }, warnings);
        }

        [TestMethod]
        public void ValidationResultWithOnlyWarningsHasNoErrors()
        {
            var (errors, warnings) = TiaOpennessHmiUnifiedOperations.ReadValidationLists(new StubValidationResultWarningsOnly());
            Assert.AreEqual(0, errors.Count);
            CollectionAssert.AreEqual(new[] { "address unusual" }, warnings);
        }

        [TestMethod]
        public void ValidationMessagesFallBackToTheResultTextWithoutErrorsOrWarningsMembers()
        {
            var (errors, warnings) = TiaOpennessHmiUnifiedOperations.ReadValidationLists(new StubValidationResultWithoutErrors());
            CollectionAssert.AreEqual(new[] { "opaque validation result" }, errors);
            Assert.AreEqual(0, warnings.Count);
        }

        [TestMethod]
        public void TopologyPropertiesAreReportedAsTheReferencedObjectName()
        {
            var connection = new StubConnection();
            Assert.AreEqual("Connection_1", Invoke("ReadConnectionProperty", connection, "Name"));
            Assert.AreEqual(true, Invoke("ReadConnectionProperty", connection, "DisabledAtStartup"));
            Assert.AreEqual("PLC_1", Invoke("ReadConnectionProperty", connection, "Partner"));
            Assert.IsNull(Invoke("ReadConnectionProperty", connection, "Station"));
        }

        [TestMethod]
        public void ConnectionPropertiesAreKeyedByCamelCaseJsonFields()
        {
            var values = (Dictionary<string, object>)Invoke(
                "ReadConnectionProperties", new StubConnection(), HmiConnectionPropertyCatalog.ReadProperties);

            foreach (var property in HmiConnectionPropertyCatalog.ReadProperties)
            {
                Assert.IsTrue(
                    values.ContainsKey(HmiConnectionPropertyCatalog.ToJsonField(property)),
                    "missing field for " + property);
            }

            Assert.AreEqual("Connection_1", values["name"]);
            Assert.AreEqual("PLC_1", values["partner"]);
        }

        private enum StubExportOptions
        {
            None = 0,
            WithDefaults = 1,
            WithReadOnly = 2
        }

        private enum StubImportOptions
        {
            None = 0,
            Override = 1
        }

        private sealed class StubExportTarget
        {
            public void Export(FileInfo file)
            {
            }

            public void Export(FileInfo file, StubExportOptions options)
            {
            }
        }

        private sealed class StubWithoutExport
        {
            public void Export(string path)
            {
            }
        }

        private sealed class StubValidationResult
        {
            public string PropertyName => "InitialAddress";

            public string[] Errors => new[] { "address invalid", "driver unknown" };

            public string[] Warnings => new[] { "driver deprecated" };
        }

        private sealed class StubValidationResultWarningsOnly
        {
            public string PropertyName => "InitialAddress";

            public string[] Errors => new string[0];

            public string[] Warnings => new[] { "address unusual" };
        }

        private sealed class StubValidationResultWithoutErrors
        {
            public override string ToString()
            {
                return "opaque validation result";
            }
        }

        private sealed class StubConnection
        {
            public string Name => "Connection_1";

            public string CommunicationDriver => "SIMATIC S7 1500";

            public string InitialAddress => "192.0.2.10";

            public bool DisabledAtStartup => true;

            public string Comment => "stub";

            public StubNamedObject Partner => new StubNamedObject("PLC_1");

            public StubNamedObject Node => new StubNamedObject("PROFINET interface_1");

            public object Station => null;
        }

        private sealed class StubNamedObject
        {
            public StubNamedObject(string name)
            {
                Name = name;
            }

            public string Name { get; }
        }
    }
}
