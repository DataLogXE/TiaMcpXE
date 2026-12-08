// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>Argument handling of TiaVersionControl that needs no TIA Portal.</summary>
    [TestClass]
    public sealed class VersionControlOperationsTests
    {
        [TestMethod]
        public void DirectionAcceptsBothSpellingsOfTheTwoModes()
        {
            Assert.AreEqual("ProjectToWorkspace", TiaOpennessVersionControlOperations.ParseDirection("projectToWorkspace"));
            Assert.AreEqual("ProjectToWorkspace", TiaOpennessVersionControlOperations.ParseDirection("export"));
            Assert.AreEqual("WorkspaceToProject", TiaOpennessVersionControlOperations.ParseDirection(" WorkspaceToProject "));
            Assert.AreEqual("WorkspaceToProject", TiaOpennessVersionControlOperations.ParseDirection("import"));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessVersionControlOperations.ParseDirection("both"));
        }

        [TestMethod]
        public void RelativeDirectoryStaysBelowTheWorkspaceRoot()
        {
            Assert.AreEqual("\\", TiaOpennessVersionControlOperations.NormalizeRelativeDirectory(null));
            Assert.AreEqual(@"\PLC_1\Program blocks", TiaOpennessVersionControlOperations.NormalizeRelativeDirectory("PLC_1/Program blocks/"));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessVersionControlOperations.NormalizeRelativeDirectory(@"..\outside"));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessVersionControlOperations.NormalizeRelativeDirectory(@"C:\other"));
        }
    }
}
