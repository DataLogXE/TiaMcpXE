// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// Classic HMI import files that would end the TIA Portal process are refused before the import.
    /// </summary>
    [TestClass]
    public sealed class HmiClassicImportGuardTests
    {
        private static string Screen(string item)
        {
            return "<Document><Hmi.Screen.Screen ID=\"0\"><ObjectList><Hmi.Screen.ScreenLayer ID=\"1\" CompositionName=\"Layers\"><ObjectList>"
                + item + "</ObjectList></Hmi.Screen.ScreenLayer></ObjectList></Hmi.Screen.Screen></Document>";
        }

        [TestMethod]
        public void DownloadWithoutConnectionModesNamesTheLimit()
        {
            var station = TiaOpennessHmiClassicOperations.NoDownloadModes(true, "HMI_RT_1");
            var panel = TiaOpennessHmiClassicOperations.NoDownloadModes(false, "HMI_1");

            Assert.AreEqual(McpErrorCodes.OperationNotSupported, station.Code);
            StringAssert.Contains(station.Message, "PC station");
            Assert.AreEqual(McpErrorCodes.OperationNotSupported, panel.Code);
            StringAssert.Contains(panel.Message, "HMI_1");
        }

        [TestMethod]
        public void CircleWithDifferentHeightIsRefused()
        {
            var problems = HmiClassicImportGuard.FindCrashingContent(Screen(
                "<Hmi.Screen.Circle ID=\"2\" CompositionName=\"ScreenItems\"><AttributeList><Width>120</Width><Height>60</Height>"
                + "<ObjectName>Lamp</ObjectName></AttributeList></Hmi.Screen.Circle>"));

            Assert.AreEqual(1, problems.Count);
            StringAssert.Contains(problems[0], "Lamp");
        }

        [TestMethod]
        public void SquareCircleAndOtherItemsPass()
        {
            var problems = HmiClassicImportGuard.FindCrashingContent(Screen(
                "<Hmi.Screen.Circle ID=\"2\"><AttributeList><Width>80</Width><Height>80</Height></AttributeList></Hmi.Screen.Circle>"
                + "<Hmi.Screen.Ellipse ID=\"3\"><AttributeList><Width>120</Width><Height>60</Height></AttributeList></Hmi.Screen.Ellipse>"));

            Assert.AreEqual(0, problems.Count);
        }

        [TestMethod]
        public void MalformedXmlIsReported()
        {
            Assert.AreEqual(1, HmiClassicImportGuard.FindCrashingContent("<Document>").Count);
        }

        [TestMethod]
        public void ConnectionWithoutDriverIsRefused()
        {
            const string Connection = "<Document><Hmi.Communication.Connection ID=\"0\"><AttributeList>{0}<Name>Con1</Name></AttributeList></Hmi.Communication.Connection></Document>";
            var problems = HmiClassicImportGuard.FindCrashingContent(string.Format(Connection, string.Empty));

            Assert.AreEqual(1, problems.Count);
            StringAssert.Contains(problems[0], "Con1");
            Assert.AreEqual(0, HmiClassicImportGuard.FindCrashingContent(string.Format(Connection, "<Driver>SIMATIC S7 1500</Driver>")).Count);
        }
    }
}
