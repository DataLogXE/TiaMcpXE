using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>masterCopyCreate finds its source object in every folder level, by name or by folder path.</summary>
    [TestClass]
    public class MasterCopySourceTests
    {
        public sealed class Item
        {
            public string Name { get; set; }
        }

        public sealed class Group
        {
            public string Name { get; set; }

            public List<Item> Blocks { get; } = new List<Item>();

            public List<Item> Types { get; } = new List<Item>();

            public List<Item> TagTables { get; } = new List<Item>();

            public List<Item> WatchTables { get; } = new List<Item>();

            public List<Group> Groups { get; } = new List<Group>();

            public Group Add(string name)
            {
                var group = new Group { Name = name };
                Groups.Add(group);
                return group;
            }
        }

        public sealed class Plc
        {
            public Group BlockGroup { get; } = new Group();

            public Group TypeGroup { get; } = new Group();

            public Group TagTableGroup { get; } = new Group();

            public Group WatchAndForceTableGroup { get; } = new Group();
        }

        private static object Find(Plc plc, string kind, string nameOrPath)
        {
            return TiaOpennessProjectLibraryOperations.FindMasterCopySource(
                plc, TiaOpennessProjectLibraryOperations.MasterCopySourceKinds[kind], nameOrPath);
        }

        private static Item AddBlock(Group group, string name)
        {
            var block = new Item { Name = name };
            group.Blocks.Add(block);
            return block;
        }

        [TestMethod]
        public void Block_IsFoundInEveryFolderLevel()
        {
            var plc = new Plc();
            var level1 = plc.BlockGroup.Add("FolderA");
            var level2 = level1.Add("FolderB");
            var level3 = level2.Add("FolderC");
            var blocks = new[] { plc.BlockGroup, level1, level2, level3 }.Select((g, i) => AddBlock(g, "Block" + i)).ToArray();

            for (var i = 0; i < blocks.Length; i++)
            {
                Assert.AreSame(blocks[i], Find(plc, "PlcCodeBlock", "Block" + i), "level " + i);
            }

            Assert.AreSame(blocks[3], Find(plc, "PlcCodeBlock", "block3"));
            Assert.IsNull(Find(plc, "PlcCodeBlock", "Block4"));
        }

        [TestMethod]
        public void Block_IsFoundBehindMoreThan21Folders()
        {
            var plc = new Plc();
            for (var i = 0; i < 40; i++)
            {
                plc.BlockGroup.Add("Folder" + i);
            }

            var direct = AddBlock(plc.BlockGroup.Groups[30], "Direct");
            var nested = AddBlock(plc.BlockGroup.Groups[39].Add("Sub"), "Nested");

            Assert.AreSame(direct, Find(plc, "PlcCodeBlock", "Direct"));
            Assert.AreSame(nested, Find(plc, "PlcCodeBlock", "Nested"));
        }

        [TestMethod]
        public void Object_IsFoundByItsFolderPath()
        {
            var plc = new Plc();
            var block = AddBlock(plc.BlockGroup.Add("FolderA").Add("FolderB"), "MyBlock");

            Assert.AreSame(block, Find(plc, "PlcCodeBlock", "FolderA/FolderB/MyBlock"));
            Assert.AreSame(block, Find(plc, "PlcCodeBlock", "/foldera / folderb / myblock"));
            Assert.IsNull(Find(plc, "PlcCodeBlock", "FolderA/MyBlock"));
            Assert.IsNull(Find(plc, "PlcCodeBlock", "FolderA/FolderB"));
            Assert.IsNull(Find(plc, "PlcCodeBlock", "FolderB/MyBlock"));
        }

        [TestMethod]
        public void NamesWithSlashAndSpecialCharacters_AreFound()
        {
            var plc = new Plc();
            var folder = plc.BlockGroup.Add("A").Add("In/Out");
            var block = AddBlock(folder, "M1/M2 x-1.ü");

            Assert.AreSame(block, Find(plc, "PlcCodeBlock", "M1/M2 x-1.ü"));
            Assert.AreSame(block, Find(plc, "PlcCodeBlock", "A/In/Out/M1/M2 x-1.ü"));
            Assert.AreSame(folder, Find(plc, "PlcBlockGroup", "A/In/Out"));
        }

        [TestMethod]
        public void FolderAndBlockWithTheSameName_AreKeptApart()
        {
            var plc = new Plc();
            var folder = plc.BlockGroup.Add("Pump");
            var block = AddBlock(folder, "Pump");

            Assert.AreSame(block, Find(plc, "PlcCodeBlock", "Pump"));
            Assert.AreSame(block, Find(plc, "PlcCodeBlock", "Pump/Pump"));
            Assert.AreSame(folder, Find(plc, "PlcBlockGroup", "Pump"));
            Assert.IsNull(Find(plc, "PlcBlockGroup", "Pump/Pump"));
        }

        [TestMethod]
        public void FolderKind_TakesThePathOnly()
        {
            var plc = new Plc();
            var pumps = plc.BlockGroup.Add("Motors").Add("Pumps");
            plc.BlockGroup.Add("Motors2");

            Assert.AreSame(pumps, Find(plc, "PlcBlockGroup", "Motors/Pumps"));
            Assert.AreSame(plc.BlockGroup.Groups[1], Find(plc, "PlcBlockGroup", "Motors2"));
            Assert.IsNull(Find(plc, "PlcBlockGroup", "Pumps"));
            Assert.IsNull(Find(plc, "PlcBlockGroup", "/"));
        }

        [TestMethod]
        public void OtherKinds_AreFoundInNestedFolders()
        {
            var plc = new Plc();
            var item = new Item { Name = "Nested" };
            plc.TypeGroup.Add("A").Add("B").Types.Add(item);
            plc.TagTableGroup.Add("A").Add("B").TagTables.Add(item);
            plc.WatchAndForceTableGroup.Add("A").Add("B").WatchTables.Add(item);

            foreach (var kind in new[] { "PlcType", "PlcTagTable", "PlcWatchTable" })
            {
                Assert.AreSame(item, Find(plc, kind, "Nested"), kind);
                Assert.AreSame(item, Find(plc, kind, "A/B/Nested"), kind + " by path");
            }
        }
    }
}
