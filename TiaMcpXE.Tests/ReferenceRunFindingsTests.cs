// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Findings of the reference run "filling station" (strong model over MCP).</summary>
    [TestClass]
    public sealed class ReferenceRunFindingsTests
    {
        [TestMethod]
        public void FirmwareProbeKeepsEveryFieldOfTheCreateResult()
        {
            var inner = new
            {
                created = true,
                name = "PLC_1",
                headItemName = "PLC_1",
                softwareKind = "PlcSoftware",
                securityPrerequisites = new { masterSecret = "required" }
            };

            var result = (IDictionary<string, object>)TiaBridgeService.AugmentCreateResultObject(inner, "2.9", new[] { "4.0", "2.9" });

            Assert.IsNotNull(result["securityPrerequisites"], "the CPU notice points to securityPrerequisites");
            Assert.AreEqual("PlcSoftware", result["softwareKind"]);
            Assert.AreEqual("2.9", result["firmwareVersionUsed"]);
            Assert.AreEqual("4.0, 2.9", result["candidatesTried"]);
            Assert.AreEqual(true, result["firmwareProbed"]);
        }

        [TestMethod]
        public void BoolTagOnANonColorPropertyPointsToRangeEntries()
        {
            var hint = TiaOpennessHmiUnifiedOperations.BoolRangeEntriesHint("Visible");

            StringAssert.Contains(hint, "rangeEntries");
            StringAssert.Contains(hint, "{\"from\":0,\"to\":0,\"value\":\"false\"},{\"from\":1,\"to\":1,\"value\":\"true\"}");
        }

        [TestMethod]
        public void ReplacingALibraryTypeInstancePointsToTheProjectLibrary()
        {
            // Reference run 3: messages of TIA V21 for a block that is the instance of a type in work.
            var sd = TiaOpennessPlcSoftwareOperations.SdImportHint(new[] { "Import failed because an object with the name 'FB_Pumpe' already exists in the plc." }, "FUNCTION_BLOCK \"FB_Pumpe\"");
            var scl = TiaOpennessPlcSoftwareOperations.LibraryTypeInstanceHint("The test environment for FB_Pumpe V 1.0.1 cannot be deleted or replaced because a test instance cannot be deleted or replaced.");

            StringAssert.Contains(sd, "TiaProjectLibrary(typeCreateFromDocument)");
            StringAssert.Contains(scl, "createOptions Override");
            Assert.IsNull(TiaOpennessPlcSoftwareOperations.LibraryTypeInstanceHint("Syntax error in line 3."));
        }

        [TestMethod]
        public void MasterCopyInstantiateNoLongerRequiresAnExplicitProjectPath()
        {
            var source = File.ReadAllText(Path.Combine(RepositorySource.RepositoryRoot, "TiaMcpXE.Bridge", "TiaOpennessGlobalLibraryContentOperations.cs"));

            Assert.IsFalse(source.Contains("args.path (open project) is required for tia.library.master_copy.instantiate."),
                "an empty project key resolves to the only open project; TiaDevice(create) with transferTemplate relies on it");
        }
    }
}
