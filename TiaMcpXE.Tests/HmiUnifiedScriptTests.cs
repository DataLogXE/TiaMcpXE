// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;
using static TiaMcpXE.Tests.HmiUnifiedReadTests;

namespace TiaMcpXE.Tests
{
    /// <summary>scriptSearch and scriptEdit of the WinCC Unified operations against stand-in Openness types.</summary>
    [TestClass]
    public sealed class HmiUnifiedScriptTests
    {
        private const BindingFlags Private = BindingFlags.NonPublic | BindingFlags.Static;

        private const string PopupCall = "HMIRuntime.UI.SysFct.OpenScreenInPopup(\"Selection\", \"Selector\", true, \"Selection of product\", 15, 40, false, \"./Screen\");";

        private static object Invoke(string methodName, params object[] arguments)
        {
            var method = typeof(TiaOpennessHmiUnifiedOperations)
                .GetMethods(Private)
                .Single(m => string.Equals(m.Name, methodName, StringComparison.Ordinal) && m.GetParameters().Length == arguments.Length);
            try
            {
                return method.Invoke(null, arguments);
            }
            catch (TargetInvocationException ex) when (ex.InnerException != null)
            {
                throw ex.InnerException;
            }
        }

        private static object Value(object o, string name)
        {
            return o.GetType().GetProperty(name).GetValue(o, null);
        }

        private static StubEngineeringObject TappedScript;
        private static StubEngineeringObject PopupDynamization;

        private static StubHmiSoftware Hmi()
        {
            TappedScript = new StubEngineeringObject(
                ("ScriptCode", "\r\n  let x = 1;\r\n  " + PopupCall + "\r\n"),
                ("GlobalDefinitionAreaScriptCode", "import * as FpLib from \"FpLib\";\r\n"),
                ("Async", true));
            var button = new StubScreenItem("btnSelect");
            button.EventHandlers.Add(new StubEventHandler("Tapped", TappedScript));

            PopupDynamization = new StubEngineeringObject(
                ("DynamizationType", "Script"),
                ("PropertyName", "ProcessValue"),
                ("ScriptCode", "if (popup) { OpenScreenInPopup(popup, popup, true, \"Hinweise\", 100, 100); }\r\nreturn \"x\";"));
            var field = new StubScreenItem("ioController");
            field.Dynamizations.Add(PopupDynamization);
            field.Dynamizations.Add(new StubEngineeringObject(("DynamizationType", "Tag"), ("PropertyName", "Visible"), ("Tag", "T1")));

            var screen = new StubScreen("SV_Main");
            screen.ScreenItems.Add(button);
            screen.ScreenItems.Add(field);
            var hmi = new StubHmiSoftware();
            hmi.ScreenGroups.Add(new StubGroup("16 SV", screen));
            hmi.Screens.Add(new StubScreen("Root"));
            return hmi;
        }

        private static IList Edits(object hmi, bool dryRun, string json, Action<Action> write = null)
        {
            var parsed = Invoke("ParseScriptEdits", json);
            var result = Invoke("EditScriptsCore", hmi, parsed, dryRun, write ?? (a => a()), new List<string>());
            return (IList)Value(result, "edits");
        }

        [TestMethod]
        public void ScriptSearchReportsItemHandlerFieldAndLine()
        {
            var result = Invoke("SearchScriptsCore", Hmi(), "OpenScreenInPopup", true, null, null, null, true, null);
            Assert.AreEqual(2, Value(result, "hitCount"));
            Assert.AreEqual(2, Value(result, "scannedScreens"));
            var screen = ((IList)Value(result, "results")).Cast<object>().Single();
            Assert.AreEqual("SV_Main", Value(screen, "screen"));
            Assert.AreEqual("16 SV", Value(screen, "groupPath"));
            var hits = ((IList)Value(screen, "hits")).Cast<object>().ToList();
            Assert.AreEqual("btnSelect", Value(hits[0], "item"));
            Assert.AreEqual("event:Tapped", Value(hits[0], "handler"));
            Assert.AreEqual(TiaOpennessHmiUnifiedOperations.ScriptFieldCode, Value(hits[0], "field"));
            Assert.AreEqual(3, Value(hits[0], "line"));
            Assert.AreEqual(PopupCall, Value(hits[0], "text"), "Hit text is the trimmed line.");
            Assert.AreEqual("dynamization:ProcessValue", Value(hits[1], "handler"), "Tag dynamizations carry no script.");

            var limited = Invoke("SearchScriptsCore", Hmi(), "OpenScreenInPopup", true, null, null, null, true, 1);
            Assert.AreEqual(1, Value(limited, "hitCount"));
            Assert.AreEqual(true, Value(limited, "truncated"));

            var global = Invoke("SearchScriptsCore", Hmi(), "^import", false, null, null, null, true, null);
            var globalHit = ((IList)Value(((IList)Value(global, "results"))[0], "hits"))[0];
            Assert.AreEqual(TiaOpennessHmiUnifiedOperations.ScriptFieldGlobalDefinitions, Value(globalHit, "field"));

            Assert.ThrowsException<ArgumentException>(() => Invoke("SearchScriptsCore", Hmi(), "(", true, null, null, null, true, null));
        }

        [TestMethod]
        public void ScriptEditDryRunPlansWithoutWriting()
        {
            var hmi = Hmi();
            var before = (string)TappedScript.GetAttribute("ScriptCode");
            var edits = Edits(hmi, true,
                "[{\"screen\":\"sv_main\",\"item\":\"btnSelect\",\"handler\":\"event:tapped\",\"before\":\"true, \\\"Selection of product\\\", 15\",\"after\":\"true, \\\"\\\", 15\"}]");
            Assert.AreEqual("planned", Value(edits[0], "status"));
            Assert.AreEqual(before, TappedScript.GetAttribute("ScriptCode"), "Dry run leaves the script untouched.");
        }

        [TestMethod]
        public void ScriptEditReplacesSnippetsOnEventsAndDynamizations()
        {
            var hmi = Hmi();
            var writes = 0;
            var edits = Edits(hmi, false,
                "[{\"screen\":\"SV_Main\",\"item\":\"btnSelect\",\"handler\":\"event:Tapped\",\"before\":\"\\\"Selection of product\\\"\",\"after\":\"\\\"\\\"\"},"
                + "{\"screen\":\"SV_Main\",\"item\":\"btnSelect\",\"handler\":\"event:Tapped\",\"before\":\"let x = 1;\",\"after\":\"let x = 2;\"},"
                + "{\"screen\":\"SV_Main\",\"item\":\"ioController\",\"handler\":\"dynamization:ProcessValue\",\"before\":\"\\\"Hinweise\\\"\",\"after\":\"\\\"\\\"\"}]",
                a =>
                {
                    writes++;
                    a();
                });
            CollectionAssert.AreEqual(new[] { "applied", "applied", "applied" }, edits.Cast<object>().Select(e => Value(e, "status")).ToArray());
            Assert.AreEqual(1, writes, "All changes in one write transaction.");
            var code = (string)TappedScript.GetAttribute("ScriptCode");
            StringAssert.Contains(code, "OpenScreenInPopup(\"Selection\", \"Selector\", true, \"\", 15");
            StringAssert.Contains(code, "let x = 2;", "Edits on one script apply in order.");
            StringAssert.Contains(code, "\r\n", "Line breaks of the script are kept.");
            StringAssert.Contains((string)PopupDynamization.GetAttribute("ScriptCode"), "true, \"\", 100");
            Assert.AreEqual(true, TappedScript.GetAttribute("Async"), "Handler settings stay unchanged.");
        }

        [TestMethod]
        public void ScriptEditRejectsMissingAmbiguousAndUnknownTargets()
        {
            var hmi = Hmi();
            var edits = Edits(hmi, false,
                "[{\"screen\":\"SV_Main\",\"item\":\"btnSelect\",\"handler\":\"event:Tapped\",\"before\":\"not in script\",\"after\":\"x\"},"
                + "{\"screen\":\"SV_Main\",\"item\":\"btnSelect\",\"handler\":\"event:Tapped\",\"before\":\"Selection\",\"after\":\"x\"},"
                + "{\"screen\":\"SV_Main\",\"item\":\"btnSelect\",\"handler\":\"event:Down\",\"before\":\"x\",\"after\":\"y\"},"
                + "{\"screen\":\"Missing\",\"handler\":\"event:Loaded\",\"before\":\"x\",\"after\":\"y\"}]");
            CollectionAssert.AreEqual(
                new[] { "mismatch", "ambiguous", "notFound", "notFound" },
                edits.Cast<object>().Select(e => Value(e, "status")).ToArray());
            StringAssert.Contains((string)TappedScript.GetAttribute("ScriptCode"), "\"Selection of product\"", "Rejected edits change nothing.");

            Assert.ThrowsException<ArgumentException>(() => Invoke("ParseScriptEdits", "[{\"screen\":\"S\",\"handler\":\"event:Tapped\",\"before\":\"\",\"after\":\"x\"}]"));
            Assert.ThrowsException<ArgumentException>(() => Invoke("ParseScriptEdits", "[{\"screen\":\"S\",\"handler\":\"event:Tapped\",\"field\":\"Async\",\"before\":\"a\",\"after\":\"x\"}]"));
            Assert.ThrowsException<ArgumentException>(() => Invoke("ParseScriptEdits", "not json"));
        }
    }
}
