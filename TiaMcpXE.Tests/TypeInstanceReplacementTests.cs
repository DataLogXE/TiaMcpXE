using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>A block that becomes the instance of a new library type keeps its folder and is never lost.</summary>
    [TestClass]
    public class TypeInstanceReplacementTests
    {
        public sealed class Block
        {
            public string Name { get; set; }

            public int Number { get; private set; }

            public bool AutoNumber { get; private set; }

            public bool Typed { get; set; }

            public bool RefuseDelete { get; set; }

            public BlockList Owner { get; set; }

            public Block With(int number, bool autoNumber)
            {
                Number = number;
                AutoNumber = autoNumber;
                return this;
            }

            public void Delete()
            {
                if (RefuseDelete)
                {
                    throw new InvalidOperationException("Protected");
                }

                Owner.Remove(this);
            }

            public void SetAttribute(string name, object value)
            {
                if (name == "AutoNumber")
                {
                    AutoNumber = (bool)value;
                }
                else if (AutoNumber)
                {
                    throw new InvalidOperationException("Number is assigned automatically");
                }
                else
                {
                    Number = (int)value;
                }
            }
        }

        public sealed class MasterCopy
        {
            public Block Source { get; set; }
        }

        public sealed class BlockList : List<Block>
        {
            public bool RefuseCreate { get; set; }

            public Block Put(string name, int number = 1, bool autoNumber = true)
            {
                var block = new Block { Name = name, Owner = this }.With(number, autoNumber);
                Add(block);
                return block;
            }

            public Block CreateFrom(MasterCopy copy)
            {
                if (RefuseCreate)
                {
                    throw new InvalidOperationException("Refused");
                }

                return Put(copy.Source.Name, copy.Source.Number, copy.Source.AutoNumber);
            }
        }

        public sealed class Group
        {
            public string Name { get; set; }

            public BlockList Blocks { get; } = new BlockList();

            public List<Group> Groups { get; } = new List<Group>();

            public Group Add(string name)
            {
                Groups.Add(new Group { Name = name });
                return Groups.Last();
            }
        }

        public sealed class MasterCopyList : List<MasterCopy>
        {
            public bool Refuse { get; set; }

            public MasterCopy Create(Block source)
            {
                if (Refuse)
                {
                    throw new InvalidOperationException("Not copyable");
                }

                Add(new MasterCopy { Source = source });
                return this.Last();
            }
        }

        public sealed class FolderList : List<Folder>
        {
            public bool RefuseCopies { get; set; }

            public Folder Create(string name)
            {
                var folder = new Folder { Name = name, Owner = this };
                folder.MasterCopies.Refuse = RefuseCopies;
                Add(folder);
                return folder;
            }
        }

        public sealed class Folder
        {
            public string Name { get; set; }

            public FolderList Owner { get; set; }

            public FolderList Folders { get; } = new FolderList();

            public MasterCopyList MasterCopies { get; } = new MasterCopyList();

            public void Delete()
            {
                Owner.Remove(this);
            }
        }

        private readonly Group _root = new Group();
        private readonly Folder _library = new Folder { Name = "Master copies" };

        private object Replace(Func<TiaOpennessProjectLibraryOperations.PlcObjectLocation, object> create, out TiaOpennessProjectLibraryOperations.PlcObjectLocation instance)
        {
            var existing = TiaOpennessProjectLibraryOperations.FindPlcObjectInGroup(_root, "Motor");
            return TiaOpennessProjectLibraryOperations.ReplaceByTypeInstance(_root, existing, _library, () => create(existing), out instance);
        }

        private static object CreateInstance(object group, int number)
        {
            ((Group)group).Blocks.Put("Motor", number).Typed = true;
            return "result";
        }

        [TestMethod]
        public void Location_NamesFolderAndPath()
        {
            var nested = _root.Add("A").Add("In/Out");
            var block = nested.Blocks.Put("Motor");
            _root.Blocks.Put("Main");

            var found = TiaOpennessProjectLibraryOperations.FindPlcObjectInGroup(_root, "motor");
            Assert.AreSame(block, found.Item);
            Assert.AreSame(nested, found.Group);
            Assert.AreEqual("A/In/Out", found.GroupPath);
            Assert.AreEqual(string.Empty, TiaOpennessProjectLibraryOperations.FindPlcObjectInGroup(_root, "Main").GroupPath);
            Assert.IsNull(TiaOpennessProjectLibraryOperations.FindPlcObjectInGroup(_root, "Nope"));
        }

        [TestMethod]
        public void DocumentFileName_IsValidAndUnique()
        {
            var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Assert.AreEqual("A_B x-1.ü", TiaOpennessPlcSoftwareOperations.UniqueDocumentFileName("A/B x-1.ü", used));
            Assert.AreEqual("a_b x-1.ü_2", TiaOpennessPlcSoftwareOperations.UniqueDocumentFileName("a_b x-1.ü", used));
            Assert.AreEqual("Motor", TiaOpennessPlcSoftwareOperations.UniqueDocumentFileName("Motor", used));
        }

        [TestMethod]
        public void Instance_StaysInItsFolderAndKeepsItsNumber()
        {
            foreach (var autoNumber in new[] { true, false })
            {
                _root.Groups.Clear();
                var folder = _root.Add("A").Add("B");
                folder.Blocks.Put("Motor", 42, autoNumber);

                Assert.AreEqual("result", Replace(e => CreateInstance(e.Group, 7), out var instance));
                Assert.AreEqual("A/B", instance.GroupPath);
                Assert.IsTrue(folder.Blocks.Single().Typed);
                Assert.AreEqual(42, folder.Blocks.Single().Number);
                Assert.AreEqual(autoNumber, folder.Blocks.Single().AutoNumber);
                Assert.AreEqual(0, _library.Folders.Count, "backup folder deleted");
            }
        }

        [TestMethod]
        public void RefusedType_RestoresTheObject()
        {
            var folder = _root.Add("A");
            folder.Blocks.Put("Motor", 42, false);

            var error = Assert.ThrowsException<TiaMcpException>(() => Replace(e =>
            {
                Assert.AreEqual(0, folder.Blocks.Count);
                _root.Blocks.Put("Motor", 1);
                throw new InvalidOperationException("Name exists");
            }, out _));

            StringAssert.Contains(error.Message, "Name exists. The program object 'Motor' in folder 'A' was restored.");
            Assert.AreEqual(42, folder.Blocks.Single().Number);
            Assert.AreEqual(0, _root.Blocks.Count, "unfinished object removed");
            Assert.AreEqual(0, _library.Folders.Count);
        }

        [TestMethod]
        public void MissingInstance_RestoresTheObject()
        {
            var folder = _root.Add("A");
            folder.Blocks.Put("Motor", 42);

            Assert.AreEqual("result", Replace(e => "result", out var instance));
            Assert.IsNull(instance);
            Assert.AreEqual(42, folder.Blocks.Single().Number);
        }

        [TestMethod]
        public void FailedRestore_KeepsTheMasterCopyAndNamesIt()
        {
            var folder = _root.Add("A");
            folder.Blocks.Put("Motor");
            folder.Blocks.RefuseCreate = true;

            var error = Assert.ThrowsException<TiaMcpException>(() => Replace(e => throw new InvalidOperationException("Name exists"), out _));

            var backup = _library.Folders.Single();
            Assert.AreEqual("Motor", backup.MasterCopies.Single().Source.Name);
            StringAssert.Contains(error.Message, backup.Name);
            StringAssert.Contains(error.Hint, backup.Name);
        }

        [TestMethod]
        public void ObjectThatCannotBeSavedOrDeleted_IsNotTouched()
        {
            var block = _root.Add("A").Blocks.Put("Motor");
            _library.Folders.RefuseCopies = true;
            StringAssert.Contains(
                Assert.ThrowsException<TiaMcpException>(() => Replace(e => throw new AssertFailedException(), out _)).Message, "nothing was changed");

            _library.Folders.RefuseCopies = false;
            block.RefuseDelete = true;
            StringAssert.Contains(
                Assert.ThrowsException<TiaMcpException>(() => Replace(e => throw new AssertFailedException(), out _)).Message, "nothing was changed");

            Assert.AreSame(block, _root.Groups[0].Blocks.Single());
            Assert.AreEqual(0, _library.Folders.Count);
        }
    }
}
