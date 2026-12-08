// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Name discovery for set operations: suggestions for unknown member names and UMAC role keys.</summary>
    [TestClass]
    public sealed class MemberNameSuggestionTests
    {
        private static readonly string[] IoFieldMembers =
        {
            "BackColor", "ForeColor", "IOFieldType", "Left", "OutputFormat", "ProcessValue", "Text", "Top", "Width"
        };

        [TestMethod]
        public void KnownGuessIsSuggestedFirst()
        {
            var similar = TiaOpennessHmiUnifiedOperations.SimilarNames("Mode", IoFieldMembers, 5);

            Assert.AreEqual("IOFieldType", similar[0]);
        }

        [TestMethod]
        public void TyposAndSubstringsAreSuggested()
        {
            CollectionAssert.Contains(TiaOpennessHmiUnifiedOperations.SimilarNames("BackColour", IoFieldMembers, 5), "BackColor");
            CollectionAssert.Contains(TiaOpennessHmiUnifiedOperations.SimilarNames("Format", IoFieldMembers, 5), "OutputFormat");
            Assert.AreEqual(0, TiaOpennessHmiUnifiedOperations.SimilarNames("Xyzzy", IoFieldMembers, 5).Count);
        }

        [TestMethod]
        public void RoleKeysMatchIdentifierAndDisplayName()
        {
            Assert.AreEqual(
                TiaOpennessUmacOperations.NormalizeRoleKey("PLCFAdministrator"),
                TiaOpennessUmacOperations.NormalizeRoleKey("PLC F administrator"));
        }
    }
}
