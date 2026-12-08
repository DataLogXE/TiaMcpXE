// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Library folder paths as masterCopiesList prints them ("Master copies/Templates", live: masterCopyMove
    /// answered "Master copy folder not found" for that path and would have created a "Master copies" user folder as
    /// target).
    /// </summary>
    [TestClass]
    public sealed class ProjectLibraryFolderPathTests
    {
        public sealed class FakeMasterCopy
        {
            public string Name { get; set; }
        }

        public sealed class FakeFolderComposition : IEnumerable
        {
            public List<FakeFolder> Items { get; } = new List<FakeFolder>();

            public FakeFolder Create(string name)
            {
                var folder = new FakeFolder { Name = name };
                Items.Add(folder);
                return folder;
            }

            public IEnumerator GetEnumerator()
            {
                return Items.GetEnumerator();
            }
        }

        public sealed class FakeFolder
        {
            public string Name { get; set; }

            public FakeFolderComposition Folders { get; } = new FakeFolderComposition();

            public List<FakeMasterCopy> MasterCopies { get; } = new List<FakeMasterCopy>();
        }

        private static FakeFolder Library()
        {
            var root = new FakeFolder { Name = "Master copies" };
            var templates = root.Folders.Create("Templates");
            templates.Folders.Create("Types").MasterCopies.Add(new FakeMasterCopy { Name = "UDT_Motor" });
            templates.Folders.Create("Scaling").MasterCopies.Add(new FakeMasterCopy { Name = "FC_Scale" });
            return root;
        }

        [TestMethod]
        public void LeadingRootNameIsSkipped()
        {
            var root = Library();
            var created = new List<string>();
            var folder = TiaOpennessProjectLibraryOperations.ResolveLibraryFolder(root, "Master copies/Templates/Types", false);
            Assert.AreSame(root.Folders.Items[0].Folders.Items[0], folder);

            TiaOpennessProjectLibraryOperations.ResolveLibraryFolder(root, "Master copies/Archive", true, created);
            CollectionAssert.AreEqual(new[] { "Archive" }, created);
            Assert.IsFalse(root.Folders.Items.Any(f => f.Name == "Master copies"));
        }

        [TestMethod]
        public void UserFolderNamedLikeTheRootWins()
        {
            var root = Library();
            var own = root.Folders.Create("Master copies");
            Assert.AreSame(own, TiaOpennessProjectLibraryOperations.ResolveLibraryFolder(root, "Master copies", false));
        }

        [TestMethod]
        public void MasterCopyIsFoundInItsSubFolder()
        {
            var method = typeof(TiaOpennessProjectLibraryOperations).GetMethod("MasterCopyHolders", BindingFlags.NonPublic | BindingFlags.Static);
            var holders = ((IEnumerable)method.Invoke(null, new object[] { Library(), "fc_scale", string.Empty })).Cast<object>().ToList();
            Assert.AreEqual(1, holders.Count);
            StringAssert.Contains(holders[0].ToString(), "Templates/Scaling");
        }
    }
}
