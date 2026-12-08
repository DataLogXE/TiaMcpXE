// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class HmiUnifiedLanguageAndFontMatchTests
    {
        [TestMethod]
        public void CultureFindsAnEntryThatShowsOnlyTheDisplayName()
        {
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.LanguageAndFontMatches("German (Germany)", null, "de-DE"));
            Assert.IsFalse(TiaOpennessHmiUnifiedOperations.LanguageAndFontMatches("English (United States)", null, "de-DE"));
        }

        [TestMethod]
        public void DisplayNameAndExplicitCultureStillMatch()
        {
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.LanguageAndFontMatches("German (Germany)", null, "german (germany)"));
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.LanguageAndFontMatches("German (Germany)", null, "German"));
            Assert.IsTrue(TiaOpennessHmiUnifiedOperations.LanguageAndFontMatches("Deutsch", "de-DE", "de-de"));
        }

        [TestMethod]
        public void DisplayNameMapsToCulture()
        {
            Assert.AreEqual("de-DE", TiaOpennessHmiUnifiedOperations.CultureNameFromDisplayName("German (Germany)"));
            Assert.AreEqual("en-US", TiaOpennessHmiUnifiedOperations.CultureNameFromDisplayName("English (United States)"));
            Assert.IsNull(TiaOpennessHmiUnifiedOperations.CultureNameFromDisplayName("Klingon (Qo'noS)"));
        }
    }
}
