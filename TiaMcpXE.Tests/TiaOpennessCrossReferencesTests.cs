// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Siemens.Engineering.CrossReference;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// TiaOpennessCrossReferences against stand-in types in the Siemens.Engineering.CrossReference namespace, so the
    /// GetService lookup, the filter mapping and the Sources/References/Locations walk run without TIA Portal.
    /// </summary>
    [TestClass]
    public sealed class TiaOpennessCrossReferencesTests
    {
        [TestMethod]
        public void FilterAliasesMapToTheOpennessEnumNames()
        {
            Assert.AreEqual("AllObjects", TiaOpennessCrossReferences.NormalizeFilter(null));
            Assert.AreEqual("AllObjects", TiaOpennessCrossReferences.NormalizeFilter("all"));
            Assert.AreEqual("ObjectsWithReferences", TiaOpennessCrossReferences.NormalizeFilter("withReferences"));
            Assert.AreEqual("ObjectsWithoutReferences", TiaOpennessCrossReferences.NormalizeFilter("withoutReferences"));
            Assert.AreEqual("UnusedObjects", TiaOpennessCrossReferences.NormalizeFilter("Unused"));
            Assert.ThrowsException<ArgumentException>(() => TiaOpennessCrossReferences.NormalizeFilter("nope"));
        }

        [TestMethod]
        public void SourcesAreDescribedWithReferencesLocationsAndChildren()
        {
            var target = new StubServiceProvider();
            var result = TiaOpennessCrossReferences.List(target, "Speed", "unused");

            Assert.AreEqual(true, result["serviceAvailable"]);
            Assert.AreEqual("UnusedObjects", result["filter"]);
            Assert.AreEqual(CrossReferenceFilter.UnusedObjects, target.Service.LastFilter);
            Assert.AreEqual(1, result["count"]);

            var source = (Dictionary<string, object>)((IList)result["items"])[0];
            Assert.AreEqual("Speed", source["name"]);
            Assert.AreEqual("PLC_1", source["device"], "Openness objects are reported by name");
            Assert.IsFalse(source.ContainsKey("address"), "empty fields are left out");

            var reference = (Dictionary<string, object>)((IList)source["references"])[0];
            Assert.AreEqual("Main", reference["name"]);
            var location = (Dictionary<string, object>)((IList)reference["locations"])[0];
            Assert.AreEqual("NW1", location["referenceLocation"]);
            Assert.AreEqual("Read", location["access"]);

            var child = (Dictionary<string, object>)((IList)source["children"])[0];
            Assert.AreEqual("Speed.Low", child["name"]);
        }

        [TestMethod]
        public void MissingServiceIsReportedInsteadOfThrown()
        {
            var result = TiaOpennessCrossReferences.List(new object(), "X", null);
            Assert.AreEqual(false, result["serviceAvailable"]);
            Assert.AreEqual(true, result["notSupportedByOpenness"]);
        }

        private sealed class StubServiceProvider
        {
            public CrossReferenceService Service { get; } = new CrossReferenceService();

            public T GetService<T>()
                where T : class
            {
                return Service as T;
            }
        }

        private sealed class StubDevice
        {
            public string Name => "PLC_1";
        }

        public sealed class StubSourceObject
        {
            public string Name { get; set; }

            public string Address => string.Empty;

            public object Device => new StubDevice();

            public List<StubReferenceObject> References { get; } = new List<StubReferenceObject>();

            public List<StubSourceObject> Children { get; } = new List<StubSourceObject>();
        }

        public sealed class StubReferenceObject
        {
            public string Name => "Main";

            public string TypeName => "OB";

            public List<StubLocation> Locations { get; } = new List<StubLocation> { new StubLocation() };
        }

        public sealed class StubLocation
        {
            public string ReferenceLocation => "NW1";

            public Access Access => Access.Read;
        }
    }
}

namespace Siemens.Engineering.CrossReference
{
    using System.Collections.Generic;
    using TiaMcpXE.Tests;

    /// <summary>Stand-in for the Openness enum of the same full name.</summary>
    public enum CrossReferenceFilter
    {
        AllObjects,
        ObjectsWithReferences,
        ObjectsWithoutReferences,
        UnusedObjects
    }

    /// <summary>Stand-in for the Openness enum of the same full name.</summary>
    public enum Access
    {
        Undefined,
        Read,
        Write
    }

    /// <summary>Stand-in with the full type name the bridge resolves for GetService&lt;T&gt;.</summary>
    public sealed class CrossReferenceService
    {
        public CrossReferenceFilter? LastFilter { get; private set; }

        public StubResult GetCrossReferences(CrossReferenceFilter filter)
        {
            LastFilter = filter;
            var source = new TiaOpennessCrossReferencesTests.StubSourceObject { Name = "Speed" };
            source.References.Add(new TiaOpennessCrossReferencesTests.StubReferenceObject());
            source.Children.Add(new TiaOpennessCrossReferencesTests.StubSourceObject { Name = "Speed.Low" });
            return new StubResult { Sources = new List<object> { source } };
        }
    }

    public sealed class StubResult
    {
        public List<object> Sources { get; set; }
    }
}
