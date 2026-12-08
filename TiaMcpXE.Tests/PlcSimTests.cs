// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>TiaPlcSim argument parsing and the download selections for S7-PLCSIM (no runtime needed).</summary>
    [TestClass]
    public sealed class PlcSimTests
    {
        public enum StartModulesSelections
        {
            NoAction,
            StartModule
        }

        public sealed class StartModules
        {
            public StartModulesSelections CurrentSelection { get; set; } = StartModulesSelections.NoAction;
        }

        public enum UserManagementPreDownloadSelections
        {
            KeepOnlineUserManagementData,
            UpdateUserManagementDataButKeepOnlinePassword,
            DownloadAllUserManagementDataResetToProject
        }

        public sealed class UserManagementDownload
        {
            public UserManagementPreDownloadSelections CurrentSelection { get; set; }
        }

        [TestMethod]
        public void StartAfterDownloadFalseLeavesTheCpuInStop()
        {
            var configuration = new StartModules { CurrentSelection = StartModulesSelections.StartModule };
            var entry = TiaOpennessDownloadSupport.Handle(configuration, true, selections: TiaOpennessDownloadSupport.PlcDownloadSelections(false, null));
            Assert.AreEqual(StartModulesSelections.NoAction, configuration.CurrentSelection);
            Assert.AreEqual("selected", entry.Action);

            TiaOpennessDownloadSupport.Handle(configuration, true);
            Assert.AreEqual(StartModulesSelections.StartModule, configuration.CurrentSelection, "Default policy starts the CPU.");
        }

        [TestMethod]
        public void UserManagementDataSelectsTheRequestedAnswer()
        {
            var configuration = new UserManagementDownload();
            TiaOpennessDownloadSupport.Handle(configuration, false, selections: TiaOpennessDownloadSupport.PlcDownloadSelections(null, "reset"));
            Assert.AreEqual(UserManagementPreDownloadSelections.DownloadAllUserManagementDataResetToProject, configuration.CurrentSelection);
            TiaOpennessDownloadSupport.Handle(configuration, false, selections: TiaOpennessDownloadSupport.PlcDownloadSelections(null, "update"));
            Assert.AreEqual(UserManagementPreDownloadSelections.UpdateUserManagementDataButKeepOnlinePassword, configuration.CurrentSelection);
            Assert.IsNull(TiaOpennessDownloadSupport.PlcDownloadSelections(null, null));

            var error = Assert.ThrowsException<TiaMcpException>(() => TiaOpennessDownloadSupport.PlcDownloadSelections(null, "wipe"));
            Assert.AreEqual(McpErrorCodes.InvalidArgument, error.Code);
        }

        [TestMethod]
        public void TagNamesAcceptJsonArraysCommaListsAndTiaQuotes()
        {
            CollectionAssert.AreEqual(new[] { "Start", "\"Data\".Level" }, PlcSimRuntime.ParseNames("[\"Start\", \"\\\"Data\\\".Level\"]"));
            CollectionAssert.AreEqual(new[] { "SimData.Level", "Start" }, PlcSimRuntime.ParseNames(" SimData.Level , Start,"));
            Assert.AreEqual("SimData.Level", PlcSimRuntime.NormalizeTagName("\"SimData\".Level"));
        }

        [TestMethod]
        public void ValuesKeepJsonTextOfNumbersAndBooleans()
        {
            var values = PlcSimRuntime.ParseValues("{\"Start\": true, \"SimData.Level\": 42.5, \"SimData.Label\": \"Mixer\"}");
            Assert.AreEqual("true", values["Start"]);
            Assert.AreEqual("42.5", values["simdata.level"]);
            Assert.AreEqual("Mixer", values["SimData.Label"]);
            Assert.AreEqual(McpErrorCodes.InvalidArgument, Assert.ThrowsException<TiaMcpException>(() => PlcSimRuntime.ParseValues("[1]")).Code);
            Assert.AreEqual(McpErrorCodes.InvalidArgument, Assert.ThrowsException<TiaMcpException>(() => PlcSimRuntime.ParseValues("{oops")).Code);
        }

        [TestMethod]
        public void HexBytesAreParsedStrictly()
        {
            CollectionAssert.AreEqual(new byte[] { 0x0A, 0xFF, 0x12 }, PlcSimRuntime.ParseHex("0A FF-12"));
            CollectionAssert.AreEqual(new byte[] { 0x12, 0x34 }, PlcSimRuntime.ParseHex("0x1234"));
            foreach (var bad in new[] { "ABC", "", "zz", string.Concat(Enumerable.Repeat("00", 1025)) })
            {
                Assert.AreEqual(McpErrorCodes.InvalidArgument, Assert.ThrowsException<TiaMcpException>(() => PlcSimRuntime.ParseHex(bad)).Code, bad);
            }
        }

        [TestMethod]
        public void RuntimeErrorCodesMapToMcpErrorCodes()
        {
            Assert.AreEqual(McpErrorCodes.NotFound, PlcSimRuntime.PlcSimErrorCode("DoesNotExist"));
            Assert.AreEqual(McpErrorCodes.InvalidArgument, PlcSimRuntime.PlcSimErrorCode("TypeMismatch"));
            Assert.AreEqual(McpErrorCodes.PermissionDenied, PlcSimRuntime.PlcSimErrorCode("NoLicenseAvailable"));
            Assert.AreEqual(McpErrorCodes.PlcSimError, PlcSimRuntime.PlcSimErrorCode("InstanceNotRunning"));
        }

        [TestMethod]
        public void TagFilterIsACaseInsensitiveWildcard()
        {
            Assert.IsTrue(PlcSimRuntime.WildcardMatch("SimData.Steps[1]", "simdata.*"));
            Assert.IsTrue(PlcSimRuntime.WildcardMatch("SimData.Level", "*.Lev?l"));
            Assert.IsFalse(PlcSimRuntime.WildcardMatch("Start", "SimData*"));
        }
    }
}
