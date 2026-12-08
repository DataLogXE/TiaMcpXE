// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Findings of a user test: failed calls name the missing prerequisite and offer
    /// executable options, writes report what TIA actually did, and classic SCL is rewritten to SIMATIC SD.
    /// </summary>
    [TestClass]
    public sealed class UserTestGuidanceTests
    {
        private static PlcSecurityFacts NewCpu() => new PlcSecurityFacts
        {
            Device = "PLC_2",
            MasterSecretConfiguration = "WithoutPassword",
            UsesUmac = true
        };

        [TestMethod]
        public void NewCpuNamesMasterSecretAndFullAccessAsMissing()
        {
            var missing = PlcSecurityGuidancePlanner.Missing(NewCpu());

            Assert.AreEqual(2, missing.Count);
            StringAssert.Contains(missing[0], "master secret");
            StringAssert.Contains(missing[0], "WithoutPassword");
            StringAssert.Contains(missing[1], "Full access");
        }

        [TestMethod]
        public void OptionsOfferSecureAndTestOnlyWithExactOperations()
        {
            var options = PlcSecurityGuidancePlanner.Options(NewCpu());

            Assert.AreEqual(2, options.Count);
            var secure = options.Single(o => o.Label == "secure");
            CollectionAssert.AreEqual(
                new[] { "TiaProjectSecurity(plcMasterSecretProtect)", "TiaUmacUser(userAdd)", "TiaUmacUser(userRoleAssign)" },
                secure.Operations.Select(o => o.ToString()).ToArray());
            Assert.AreEqual("PLCAdministrator", secure.Operations[2].Args["role"]);

            var quick = options.Single(o => o.Label == "testOnly");
            CollectionAssert.AreEqual(
                new[]
                {
                    "TiaProjectSecurity(plcMasterSecretUnprotect)", "TiaUmacUser(anonymousActivate)", "TiaUmacUser(anonymousRoleAssign)"
                },
                quick.Operations.Select(o => o.ToString()).ToArray());
            StringAssert.Contains(quick.Consequence, "Lowers security");
            Assert.AreEqual("PLC_2", quick.Operations[0].Args["device"]);
        }

        [TestMethod]
        public void NewCpuWithProtectionLevelNeedsTheFullAccessPassword()
        {
            // Live test: a new CPU 1515-2 PN V2.9 (protection levels, no UMAC) had NoAccess without
            // passwords; securityPrerequisites named only the master secret.
            var facts = new PlcSecurityFacts
            {
                Device = "PLC_1",
                MasterSecretConfiguration = "WithoutPassword",
                AccessLevel = "NoAccess",
                AccessLevelPasswordsUnset = true
            };

            var missing = PlcSecurityGuidancePlanner.Missing(facts);
            Assert.AreEqual(2, missing.Count);
            StringAssert.Contains(missing[1], "password for full access");

            var options = PlcSecurityGuidancePlanner.Options(facts);
            CollectionAssert.AreEqual(
                new[] { "TiaProjectSecurity(plcMasterSecretUnprotect)", "TiaProjectSecurity(accessLevelSet)" },
                options.Single(o => o.Label == "testOnly").Operations.Select(o => o.ToString()).ToArray());
            Assert.AreEqual("FullAccess", options.Single(o => o.Label == "testOnly").Operations[1].Args["accessLevel"]);
            StringAssert.Contains((string)options.Single(o => o.Label == "secure").Operations[1].Args["passwordsJson"], "FullAccess");

            // An existing CPU: the password state cannot be read, so only a compile diagnosis counts.
            facts.AccessLevelPasswordsUnset = false;
            Assert.AreEqual(1, PlcSecurityGuidancePlanner.Missing(facts).Count);
            facts.AccessLevel = "FullAccess";
            facts.AccessLevelPasswordsUnset = true;
            Assert.AreEqual(1, PlcSecurityGuidancePlanner.Missing(facts).Count);
        }

        [TestMethod]
        public void ActiveAnonymousUserIsNotActivatedAgain()
        {
            var facts = NewCpu();
            facts.MasterSecretConfiguration = "None";
            facts.AnonymousActive = true;

            var quick = PlcSecurityGuidancePlanner.Options(facts).Single(o => o.Label == "testOnly");

            CollectionAssert.AreEqual(
                new[] { "TiaUmacUser(anonymousRoleAssign)" },
                quick.Operations.Select(o => o.ToString()).ToArray());
        }

        [TestMethod]
        public void CleanCpuHasNothingMissing()
        {
            var facts = NewCpu();
            facts.MasterSecretConfiguration = "WithPassword";
            facts.FullAccessUsers.Add("Admin");

            Assert.AreEqual(0, PlcSecurityGuidancePlanner.Missing(facts).Count);
            Assert.AreEqual(0, PlcSecurityGuidancePlanner.Options(facts).Count);
        }

        [TestMethod]
        public void UnreadableRolesNeverClaimAMissingUser()
        {
            var facts = NewCpu();
            facts.MasterSecretConfiguration = "None";
            facts.FullAccessKnown = false;

            Assert.IsFalse(PlcSecurityGuidancePlanner.FullAccessMissing(facts));
        }

        [TestMethod]
        public void CompileDiagnosisCountsAsMissingPrerequisite()
        {
            var facts = new PlcSecurityFacts { Device = "PLC_1", MasterSecretConfiguration = "None" };
            facts.CompileDiagnosisIds.Add("umacFullAccessUser");

            Assert.IsTrue(PlcSecurityGuidancePlanner.FullAccessMissing(facts));
        }

        [TestMethod]
        public void FullAccessRightIsNotTheFailSafeVariant()
        {
            Assert.IsTrue(PlcSecurityGuidancePlanner.IsFullAccessRight("Full access", null));
            Assert.IsTrue(PlcSecurityGuidancePlanner.IsFullAccessRight(null, "Plc.FullAccess"));
            Assert.IsFalse(PlcSecurityGuidancePlanner.IsFullAccessRight("Full access including fail-safe", "Plc.FullAccessInclFailSafe"));
            Assert.IsFalse(PlcSecurityGuidancePlanner.IsFullAccessRight("Read access", "Plc.ReadAccess"));
        }

        [TestMethod]
        public void GuidancePayloadSerializesMissingOptionsContextAndNextSteps()
        {
            var payload = McpGuidance.Build(
                PlcSecurityGuidancePlanner.Missing(NewCpu()),
                PlcSecurityGuidancePlanner.Options(NewCpu()),
                new { device = "PLC_2" },
                new[] { "TiaNetwork(hmiConnectionIntegrate) again." });

            var json = JsonSerializer.Serialize(payload);
            StringAssert.Contains(json, "\"missing\"");
            StringAssert.Contains(json, "\"options\"");
            StringAssert.Contains(json, "\"operation\":\"plcMasterSecretProtect\"");
            StringAssert.Contains(json, "\"context\"");
            StringAssert.Contains(json, "\"nextSteps\"");
            Assert.IsFalse(McpGuidance.Build(null, null).ContainsKey("missing"));
        }

        [TestMethod]
        public void SubnetSentenceOnlyWhenTheCpuCompiles()
        {
            var selected = new HmiConnectionIntegratePlanner.CommunicationManagementCandidate
            {
                OwnedByPath = "HMI_RT_1",
                HostsHmiSoftware = true
            };

            var clean = HmiConnectionIntegratePlanner.BuildCreateFailureHint(selected, false, "PN/IE_1", "PN/IE_1");
            StringAssert.Contains(clean, "Both interfaces are on subnet");

            var broken = HmiConnectionIntegratePlanner.BuildCreateFailureHint(
                selected, false, "PN/IE_1", "PN/IE_1", new[] { "PLC_2: compile error" });
            StringAssert.Contains(broken, "does not compile");
            Assert.IsFalse(broken.Contains("conflicting connection"));
        }

        [TestMethod]
        public void NodeDisconnectIsVerifiedByTheSubnetAfterwards()
        {
            var ok = NodeSubnetChangePlanner.Evaluate(false, null, "PN/IE_1", null);
            Assert.IsTrue(ok.Ok);
            Assert.IsTrue(ok.Changed);

            var stillOn = NodeSubnetChangePlanner.Evaluate(false, null, "PN/IE_1", "PN/IE_1");
            Assert.IsFalse(stillOn.Ok);
            StringAssert.Contains(stillOn.Message, "still on subnet 'PN/IE_1'");

            var nothingToDo = NodeSubnetChangePlanner.Evaluate(false, null, null, null);
            Assert.IsTrue(nothingToDo.Ok);
            Assert.IsFalse(nothingToDo.Changed);
        }

        [TestMethod]
        public void NodeConnectIsVerifiedAgainstTheTargetSubnet()
        {
            Assert.IsTrue(NodeSubnetChangePlanner.Evaluate(true, "PN/IE_1", null, "PN/IE_1").Ok);
            var wrong = NodeSubnetChangePlanner.Evaluate(true, "PN/IE_2", "PN/IE_1", "PN/IE_1");
            Assert.IsFalse(wrong.Ok);
            StringAssert.Contains(wrong.Message, "instead of 'PN/IE_2'");
        }

        [DataTestMethod]
        [DataRow("PROFINET", "Profinet")]
        [DataRow("Profinet/Ethernet", "Profinet")]
        [DataRow("PN/IE", "Profinet")]
        [DataRow("Industrial Ethernet", "Profinet")]
        [DataRow("Ethernet", "Profinet")]
        [DataRow(null, "Profinet")]
        [DataRow("PROFIBUS", "Profibus")]
        [DataRow("System:Subnet.Ethernet", "System:Subnet.Ethernet")]
        public void SubnetTypeSpellingsAreNormalized(string input, string expected)
        {
            Assert.AreEqual(expected, TiaOpennessNetworkOperations.NormalizeSubnetKind(input));
        }

        [TestMethod]
        public void ConnectionIsWrittenBeforePlcTag()
        {
            var ordered = HmiTagAssignmentPlanner.Order(new[]
            {
                new KeyValuePair<string, string>("PlcTag", "DB_X.Speed"),
                new KeyValuePair<string, string>("Comment", "x"),
                new KeyValuePair<string, string>("Connection", "HMI_Connection_1")
            });

            CollectionAssert.AreEqual(new[] { "Connection", "PlcTag", "Comment" }, ordered.Select(a => a.Key).ToArray());
        }

        [TestMethod]
        public void PlcTagNotFoundNamesTheConnectionAndOffersTheOthers()
        {
            Assert.IsTrue(HmiTagAssignmentPlanner.IsControllerTagNotFound(
                "Failed to set 'PlcTag': ... The controller tag DB_Template.InScreenTabState was not found."));

            var (missing, options) = HmiTagAssignmentPlanner.PlcTagNotFound(
                "PC_1920x1080",
                "InScreenTabState",
                "Template",
                "DB_Template.InScreenTabState",
                "HMI_Connection_1",
                "PLC_1",
                new[]
                {
                    new KeyValuePair<string, string>("HMI_Connection_1", "PLC_1"),
                    new KeyValuePair<string, string>("HMI_PC_Connection", "PLC_2")
                });

            StringAssert.Contains(missing[0], "connection 'HMI_Connection_1' to PLC 'PLC_1'");
            var use = options.Single(o => o.Label == "useConnection HMI_PC_Connection");
            StringAssert.Contains((string)use.Operations[0].Args["attributes"], "\"Connection\":\"HMI_PC_Connection\"");
            StringAssert.Contains((string)use.Operations[0].Args["attributes"], "\"PlcTag\":\"DB_Template.InScreenTabState\"");
            var check = options.Single(o => o.Label == "checkPlcTag");
            Assert.AreEqual("DB_Template", check.Operations[0].Args["name"]);
        }

        [TestMethod]
        public void ClassicDataBlockIsRewrittenToSd()
        {
            const string classic =
                "DATA_BLOCK \"DB_X\"\n"
                + "{ S7_Optimized_Access := 'TRUE' }\n"
                + "VERSION : 0.1\n"
                + "NON_RETAIN\n"
                + "   VAR\n"
                + "      A : Int := 5;   // speed\n"
                + "      S : Struct\n"
                + "         X : Real := 1.5;\n"
                + "      END_STRUCT;\n"
                + "      B : Bool;\n"
                + "   END_VAR\n"
                + "\n"
                + "BEGIN\n"
                + "   A := 6;\n"
                + "\n"
                + "END_DATA_BLOCK\n";

            var result = ClassicSclNormalizer.Normalize(classic);

            Assert.IsTrue(result.Changed);
            Assert.AreEqual(0, result.Remaining.Count);
            var expected =
                "{ S7_Optimized := \"TRUE\"; S7_Version := \"0.1\" }\n"
                + "DATA_BLOCK \"DB_X\"\n"
                + "   VAR\n"
                + "      A : Int;   // speed\n"
                + "      S : Struct\n"
                + "         X : Real;\n"
                + "      END_STRUCT;\n"
                + "      B : Bool;\n"
                + "   END_VAR\n"
                + "   S.X := 1.5;\n"
                + "   A := 6;\n"
                + "\n"
                + "END_DATA_BLOCK\n";
            Assert.AreEqual(expected, result.Source);
            Assert.AreEqual(0, TiaOpennessPlcSoftwareOperations.FindClassicSclMarkers(result.Source).Count);
        }

        [TestMethod]
        public void NormalizedHintAsksForSdNextTime()
        {
            StringAssert.Contains(TiaOpennessPlcSoftwareOperations.SdNormalizedHint, "normalizedSource");
            StringAssert.Contains(TiaOpennessPlcSoftwareOperations.SdNormalizedHint, "directly in SD");
        }

        [TestMethod]
        public void RetainLineBecomesVarRetain()
        {
            var result = ClassicSclNormalizer.Normalize("DATA_BLOCK \"DB_R\"\nRETAIN\nVAR\n   A : Int;\nEND_VAR\nBEGIN\nEND_DATA_BLOCK");

            Assert.AreEqual("DATA_BLOCK \"DB_R\"\nVAR RETAIN\n   A : Int;\nEND_VAR\nEND_DATA_BLOCK", result.Source);
        }

        [TestMethod]
        public void ArrayStartValuesAndDerivedDataBlocksStayMarkers()
        {
            var array = ClassicSclNormalizer.Normalize("DATA_BLOCK \"DB_A\"\nVAR\n   Arr : Array[0..1] of Int := [1, 2];\nEND_VAR\nEND_DATA_BLOCK");
            StringAssert.Contains(array.Source, "Arr : Array[0..1] of Int := [1, 2];");
            StringAssert.Contains(array.Remaining[0], "array Arr");

            var derived = ClassicSclNormalizer.Normalize("DATA_BLOCK \"DB_I\" \"UDT_X\"\nBEGIN\nEND_DATA_BLOCK");
            Assert.IsFalse(derived.Changed);
            StringAssert.Contains(derived.Remaining[0], "derived");
        }

        [TestMethod]
        public void ClassicTypeIsRewrittenToSd()
        {
            const string classic = "TYPE \"UDT_X\"\nVERSION : 0.1\n   STRUCT\n      A : Bool := TRUE;\n   END_STRUCT\n\nEND_TYPE\n";

            var result = ClassicSclNormalizer.Normalize(classic);

            Assert.AreEqual("TYPE \"UDT_X\" : STRUCT\n      A : Bool := TRUE;\n   END_STRUCT;\n\nEND_TYPE\n", result.Source);
            Assert.AreEqual(0, TiaOpennessPlcSoftwareOperations.FindClassicSclMarkers(result.Source).Count);
        }

        [TestMethod]
        public void SdSourcesStayUnchanged()
        {
            const string sd = "TYPE \"UDT_X\" : STRUCT\n   A : Bool;\nEND_STRUCT;\nEND_TYPE";
            Assert.IsFalse(ClassicSclNormalizer.Normalize(sd).Changed);
            Assert.IsFalse(ClassicSclNormalizer.Normalize("DATA_BLOCK \"DB_X\"\nVAR\n   A : Int;\nEND_VAR\nEND_DATA_BLOCK").Changed);
        }

        [TestMethod]
        public void InlineDataBlockStartValueIsAMarkerButTypeDefaultIsNot()
        {
            CollectionAssert.Contains(
                TiaOpennessPlcSoftwareOperations.FindClassicSclMarkers("DATA_BLOCK \"DB_X\"\nVAR\n   A : Int := 5;\nEND_VAR\nEND_DATA_BLOCK").ToList(),
                "start value inside VAR (Name : Type := value;)");
            Assert.AreEqual(0, TiaOpennessPlcSoftwareOperations.FindClassicSclMarkers(
                "TYPE \"UDT_X\" : STRUCT\n   A : Bool := TRUE;\nEND_STRUCT;\nEND_TYPE").Count);
        }

        [TestMethod]
        public void TypeHintShowsTheUdtExampleNotTheLadHint()
        {
            var hint = TiaOpennessPlcSoftwareOperations.SdImportHint(new[] { "Line number 2: Syntax Error" }, "TYPE \"UDT_X\" : STRUCT\nA : Foo\nEND_TYPE");
            StringAssert.Contains(hint, "TYPE \"UDT_Values\" : STRUCT");
            Assert.IsFalse(hint.Contains("RUNG"));
        }

        [TestMethod]
        public void TopLevelMembersIgnoreStructMembers()
        {
            CollectionAssert.AreEqual(
                new[] { "A", "S", "B" },
                ClassicSclNormalizer.TopLevelMembers(
                    "DATA_BLOCK \"DB_X\"\nVAR\n   A : Int;\n   S : STRUCT\n      X : Int;\n   END_STRUCT;\n   \"B\" : Bool;\nEND_VAR\nEND_DATA_BLOCK"));
            CollectionAssert.AreEqual(
                new[] { "A" },
                ClassicSclNormalizer.TopLevelMembers("TYPE\n    UDT_X : STRUCT\n        \"A\" : Bool := TRUE;\n    END_STRUCT;\nEND_TYPE"));
        }
    }
}
