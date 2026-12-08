// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>ET 200SP server module check of TiaDevice(getDetails) and TiaDeviceItem(plugNew) on reflected fakes.</summary>
    [TestClass]
    public sealed class Et200SpServerModuleTests
    {
        public sealed class FakeItem
        {
            public FakeItem(string name, string typeIdentifier, int positionNumber)
            {
                Name = name;
                TypeIdentifier = typeIdentifier;
                PositionNumber = positionNumber;
            }

            public string Name { get; }

            public string TypeIdentifier { get; }

            public int PositionNumber { get; }
        }

        public sealed class FakeDevice
        {
            public List<FakeItem> DeviceItems { get; } = new List<FakeItem>();
        }

        private static FakeDevice Station(string rackType, params FakeItem[] modules)
        {
            var device = new FakeDevice();
            device.DeviceItems.Add(new FakeItem("Rack_0", rackType, 0));
            device.DeviceItems.Add(new FakeItem("IM_1", "OrderNumber:6ES7 155-6AU01-0CN0/V4.2", 0));
            device.DeviceItems.Add(new FakeItem("BA 2xRJ45", "OrderNumber:6ES7 193-6AR00-0AA0/V0.0", 127));
            device.DeviceItems.AddRange(modules);
            return device;
        }

        private static FakeItem Di(int slot) => new FakeItem("DI_" + slot, "OrderNumber:6ES7 131-6BF00-0CA0/V2.0", slot);

        private static FakeItem Server(int slot) => new FakeItem("Server module_1", "OrderNumber:6ES7 193-6PA00-0AA0/V1.2", slot);

        [TestMethod]
        public void MissingServerModuleNamesTheSlotBehindTheLastModule()
        {
            var notice = TiaOpennessDeviceOperations.DescribeEt200SpServerModuleProblem(
                Station("System:Rack.ET200SP", Di(1), Di(2)));

            StringAssert.Contains(notice, "without server module");
            StringAssert.Contains(notice, "OrderNumber:6ES7 193-6PA00-0AA0");
            StringAssert.Contains(notice, "positionNumber 3");
        }

        [TestMethod]
        public void ServerModuleBeforeAnIoModuleIsMovedBehindIt()
        {
            var notice = TiaOpennessDeviceOperations.DescribeEt200SpServerModuleProblem(
                Station("System:Rack.ET200SP", Di(1), Server(2), Di(3)));

            StringAssert.Contains(notice, "plugMove");
            StringAssert.Contains(notice, "'Server module_1'");
            StringAssert.Contains(notice, "positionNumber 4");
        }

        [TestMethod]
        public void ServerModuleInLastSlotOrOtherStationsGiveNoNotice()
        {
            Assert.IsNull(TiaOpennessDeviceOperations.DescribeEt200SpServerModuleProblem(
                Station("System:Rack.ET200SP", Di(1), Di(2), Server(3))));
            Assert.IsNull(TiaOpennessDeviceOperations.DescribeEt200SpServerModuleProblem(
                Station("System:Rack.S71500", Di(1))));
            Assert.IsNull(TiaOpennessDeviceOperations.DescribeEt200SpServerModuleProblem(null));
        }
    }
}
