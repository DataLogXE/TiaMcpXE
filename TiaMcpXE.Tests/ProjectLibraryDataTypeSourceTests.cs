// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.IO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// typeCreateFromDocument picks TypeGroup for PLC data types: the SD export writes "TYPE" alone on a line with the name
    /// on the next one, which was taken for a block ("block type 'UDT' is not supported").
    /// </summary>
    [TestClass]
    public sealed class ProjectLibraryDataTypeSourceTests
    {
        private static bool Declares(string source)
        {
            var dir = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), "TiaMcpXE.Tests", Guid.NewGuid().ToString("N")));
            try
            {
                File.WriteAllText(Path.Combine(dir.FullName, "UDT_Motor.s7dcl"), source);
                return TiaOpennessProjectLibraryOperations.DeclaresPlcDataType(dir, "UDT_Motor");
            }
            finally
            {
                dir.Delete(true);
            }
        }

        [TestMethod]
        public void TypeAloneOnItsLineIsADataType()
        {
            Assert.IsTrue(Declares("TYPE\r\n\"UDT_Motor\"\r\nVERSION : 0.1\r\n   STRUCT\r\n      speed : Real;\r\n   END_STRUCT;\r\nEND_TYPE\r\n"));
        }

        [TestMethod]
        public void TypeWithTheNameOnTheSameLineIsADataType()
        {
            Assert.IsTrue(Declares("TYPE \"UDT_Motor\" : STRUCT\r\n   speed : Real;\r\nEND_STRUCT;\r\nEND_TYPE\r\n"));
        }

        [TestMethod]
        public void BlocksAndTypedIdentifiersAreNoDataType()
        {
            Assert.IsFalse(Declares("FUNCTION_BLOCK \"FB_Motor\"\r\nVAR_INPUT\r\n   TYPEcode : Int;\r\nEND_VAR\r\nEND_FUNCTION_BLOCK\r\n"));
            Assert.IsFalse(Declares("TYPEcode := 1;\r\n"));
        }
    }
}
