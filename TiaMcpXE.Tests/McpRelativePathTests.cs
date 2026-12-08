// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Relative file system paths are rejected before TIA is called (archive and open resolved them
    /// against the server's bin folder, and an export wrote 285 files there).
    /// </summary>
    [TestClass]
    public sealed class McpRelativePathTests
    {
        private static McpToolOperation Archive()
        {
            return McpToolRegistry.Tools.Single(t => t.Name == "TiaProject").Operations.Single(o => o.Operation == "archive");
        }

        [TestMethod]
        public void RelativeArchivePathIsRejected()
        {
            var ex = McpArgumentValidator.CheckRelativePaths(
                "TiaProject",
                Archive(),
                new Dictionary<string, string> { ["path"] = @"samples\031\000_empty.ap21", ["archivePath"] = @"samples\031.zap21" });
            Assert.IsNotNull(ex);
            Assert.AreEqual(McpErrorCodes.InvalidArgument, ex.Code);
            StringAssert.Contains(ex.Message, @"path 'samples\031\000_empty.ap21'");
            StringAssert.Contains(ex.Message, "archivePath");
        }

        [TestMethod]
        public void AbsolutePathsAndProjectNamesPass()
        {
            Assert.IsNull(McpArgumentValidator.CheckRelativePaths(
                "TiaProject",
                Archive(),
                new Dictionary<string, string> { ["path"] = "My.Project", ["archivePath"] = @"C:\Temp\a.zap21" }));
            Assert.IsNull(McpArgumentValidator.CheckRelativePaths("TiaProject", Archive(), new Dictionary<string, string> { ["path"] = "0" }));
            Assert.IsNull(McpArgumentValidator.CheckRelativePaths("TiaProject", Archive(), new Dictionary<string, string> { ["archivePath"] = @"\\server\share\a.zap21" }));
        }

        [TestMethod]
        public void PathsWithoutFolderAreRejectedWhenTheyNameAFile()
        {
            Assert.IsTrue(McpArgumentValidator.IsRelativeFileSystemPath("export.xml"));
            Assert.IsTrue(McpArgumentValidator.IsRelativeFileSystemPath("Sample.ap21", projectKey: true));
            Assert.IsFalse(McpArgumentValidator.IsRelativeFileSystemPath("Sample", projectKey: true));
            Assert.IsTrue(McpArgumentValidator.IsRelativeFileSystemPath(@"\Temp\a.xml"));
        }
    }
}
