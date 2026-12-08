// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// The catalog is the single source of truth for HmiConnection read/write whitelists and the published
    /// tool description, so both the guard and the generated text are pinned here.
    /// </summary>
    [TestClass]
    public sealed class HmiConnectionPropertyCatalogTests
    {
        [TestMethod]
        public void CatalogCoversAllDocumentedProperties()
        {
            CollectionAssert.AreEqual(
                new[]
                {
                    "Name",
                    "CommunicationDriver",
                    "InitialAddress",
                    "Online",
                    "Comment",
                    "Partner",
                    "Node",
                    "Station"
                },
                HmiConnectionPropertyCatalog.ReadProperties);
        }

        [TestMethod]
        public void WriteAndReadOnlyPropertiesPartitionTheReadList()
        {
            var partitioned = HmiConnectionPropertyCatalog.WriteProperties
                .Concat(HmiConnectionPropertyCatalog.ReadOnlyProperties)
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            var all = HmiConnectionPropertyCatalog.ReadProperties
                .OrderBy(n => n, StringComparer.Ordinal)
                .ToArray();
            CollectionAssert.AreEqual(all, partitioned);
        }

        [TestMethod]
        public void TopologyPropertiesAreReadOnly()
        {
            CollectionAssert.AreEqual(
                new[] { "Partner", "Node", "Station" },
                HmiConnectionPropertyCatalog.ReadOnlyProperties);
        }

        [TestMethod]
        public void ListPropertiesAreASubsetOfReadProperties()
        {
            foreach (var property in HmiConnectionPropertyCatalog.ListProperties)
            {
                Assert.IsTrue(
                    HmiConnectionPropertyCatalog.ReadProperties.Contains(property, StringComparer.Ordinal),
                    "list property not in read whitelist: " + property);
            }
        }

        [TestMethod]
        public void EnsureWritableAcceptsWritablePropertiesInAnyCasing()
        {
            HmiConnectionPropertyCatalog.EnsureWritable("InitialAddress");
            HmiConnectionPropertyCatalog.EnsureWritable("initialaddress");
            HmiConnectionPropertyCatalog.EnsureWritable(" comment ");
        }

        [TestMethod]
        public void EnsureWritableRejectsTopologyPropertiesWithTheWritableList()
        {
            foreach (var property in HmiConnectionPropertyCatalog.ReadOnlyProperties)
            {
                var error = Assert.ThrowsException<InvalidOperationException>(
                    () => HmiConnectionPropertyCatalog.EnsureWritable(property));
                StringAssert.Contains(error.Message, "read-only");
                StringAssert.Contains(error.Message, "InitialAddress");
            }
        }

        [TestMethod]
        public void EnsureWritableRejectsUnknownProperties()
        {
            var error = Assert.ThrowsException<InvalidOperationException>(
                () => HmiConnectionPropertyCatalog.EnsureWritable("NoSuchProperty"));
            StringAssert.Contains(error.Message, "Unknown HmiConnection property");
            StringAssert.Contains(error.Message, "CommunicationDriver");
        }

        [TestMethod]
        public void NormalizeReturnsOpennessSpellingForJsonFieldAndCasing()
        {
            Assert.AreEqual("DisabledAtStartup", HmiConnectionPropertyCatalog.Normalize("disabledAtStartup"));
            Assert.AreEqual("CommunicationDriver", HmiConnectionPropertyCatalog.Normalize("COMMUNICATIONDRIVER"));
            Assert.AreEqual("Unknown", HmiConnectionPropertyCatalog.Normalize(" Unknown "));
        }

        [TestMethod]
        public void OnlyOnlineAndItsRawAliasAreBoolean()
        {
            Assert.IsTrue(HmiConnectionPropertyCatalog.IsBoolean("Online"));
            Assert.IsTrue(HmiConnectionPropertyCatalog.IsBoolean("DisabledAtStartup"));
            foreach (var property in HmiConnectionPropertyCatalog.ReadProperties
                .Where(p => !string.Equals(p, "Online", StringComparison.Ordinal)))
            {
                Assert.IsFalse(HmiConnectionPropertyCatalog.IsBoolean(property), property);
            }
        }

        [TestMethod]
        public void OnlineIsPublishedInsteadOfTheInvertedOpennessName()
        {
            CollectionAssert.Contains(HmiConnectionPropertyCatalog.ListProperties, "Online");
            CollectionAssert.DoesNotContain(HmiConnectionPropertyCatalog.ReadProperties, "DisabledAtStartup");
            StringAssert.Contains(HmiConnectionPropertyCatalog.DescribeWritableProperties(), "Online");
            Assert.IsFalse(HmiConnectionPropertyCatalog.DescribeGetJsonFields().Contains("disabledAtStartup"));
            Assert.AreEqual("DisabledAtStartup", HmiConnectionPropertyCatalog.OpennessMember("online"));
            Assert.AreEqual("DisabledAtStartup", HmiConnectionPropertyCatalog.OpennessMember("DisabledAtStartup"));
            Assert.AreEqual("Comment", HmiConnectionPropertyCatalog.OpennessMember("comment"));
            HmiConnectionPropertyCatalog.EnsureWritable("DisabledAtStartup");
        }

        [TestMethod]
        public void RawDisabledAtStartupFalseWarnsThatTheConnectionGoesOffline()
        {
            StringAssert.Contains(
                HmiConnectionPropertyCatalog.DescribeInvertedWriteWarning("disabledAtStartup", "false"), "OFFLINE");
            Assert.IsNull(HmiConnectionPropertyCatalog.DescribeInvertedWriteWarning("DisabledAtStartup", "true"));
            Assert.IsNull(HmiConnectionPropertyCatalog.DescribeInvertedWriteWarning("Online", "false"));
            Assert.IsNull(HmiConnectionPropertyCatalog.DescribeInvertedWriteWarning("Comment", "false"));
        }

        [TestMethod]
        public void JsonFieldsAreCamelCaseAndUnique()
        {
            var fields = HmiConnectionPropertyCatalog.ReadProperties
                .Select(HmiConnectionPropertyCatalog.ToJsonField)
                .ToArray();
            Assert.AreEqual(fields.Length, fields.Distinct(StringComparer.Ordinal).Count());
            foreach (var field in fields)
            {
                Assert.IsTrue(char.IsLower(field[0]), "not camelCase: " + field);
            }
        }

        [TestMethod]
        public void DescriptionsListEveryPropertyTheyClaim()
        {
            foreach (var property in HmiConnectionPropertyCatalog.WriteProperties)
            {
                StringAssert.Contains(HmiConnectionPropertyCatalog.DescribeWritableProperties(), property);
            }

            foreach (var property in HmiConnectionPropertyCatalog.ReadOnlyProperties)
            {
                StringAssert.Contains(HmiConnectionPropertyCatalog.DescribeReadOnlyProperties(), property);
            }

            foreach (var property in HmiConnectionPropertyCatalog.ReadProperties)
            {
                StringAssert.Contains(
                    HmiConnectionPropertyCatalog.DescribeGetJsonFields(),
                    HmiConnectionPropertyCatalog.ToJsonField(property));
            }

            foreach (var property in HmiConnectionPropertyCatalog.ListProperties)
            {
                StringAssert.Contains(
                    HmiConnectionPropertyCatalog.DescribeListJsonFields(),
                    HmiConnectionPropertyCatalog.ToJsonField(property));
            }
        }
    }
}
