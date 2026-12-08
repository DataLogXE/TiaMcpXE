// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    /// <summary>
    /// itemBindTag argument model (an MCP client session: binding processValue with BackColor range entries re-bound
    /// ProcessValue and answered updated true): derived binding, rejected contradictions with suggestedCall, threshold,
    /// colors and data type checks.
    /// </summary>
    [TestClass]
    public sealed class HmiUnifiedBindingTests
    {
        private static HmiTagBindingArgs Args(string propertyName = null, string binding = null)
        {
            return new HmiTagBindingArgs
            {
                Device = "HMI_1",
                ScreenName = "Screen_1",
                Name = "IO1",
                TagName = "Level",
                PropertyName = propertyName,
                Binding = binding
            };
        }

        private static TiaMcpException PlanFails(HmiTagBindingArgs args)
        {
            return Assert.ThrowsException<TiaMcpException>(() => TiaOpennessHmiUnifiedOperations.PlanTagBinding(args));
        }

        private static Dictionary<string, string> SuggestedCall(TiaMcpException ex)
        {
            Assert.IsNotNull(ex.Details, "details.suggestedCall expected");
            return (Dictionary<string, string>)ex.Details.GetType().GetProperty("suggestedCall").GetValue(ex.Details);
        }

        [TestMethod]
        public void TagNameOnlyShowsTheTagValue()
        {
            var plan = TiaOpennessHmiUnifiedOperations.PlanTagBinding(Args());
            Assert.AreEqual(HmiTagBindingPlan.ProcessValueBinding, plan.Binding);
            Assert.AreEqual("ProcessValue", plan.PropertyName);
            Assert.AreEqual(HmiTagBindingPlan.Direct, plan.EvaluationType);
            StringAssert.Contains(plan.Derived.Single(), "binding processValue");
        }

        [TestMethod]
        public void PressedStateTagsAsPropertyNameMeansPressedStateBinding()
        {
            // Live test: toggle switch with propertyName PressedStateTags became a dynamization and
            // TIA answered "Dynamization type not supported".
            var plan = TiaOpennessHmiUnifiedOperations.PlanTagBinding(Args("PressedStateTags"));
            Assert.AreEqual(HmiTagBindingPlan.PressedStateBinding, plan.Binding);
            Assert.IsNull(plan.PropertyName);
            Assert.IsNull(plan.EvaluationType);
            StringAssert.Contains(plan.Derived.Single(), "binding pressedState");
        }

        [TestMethod]
        public void PropertyNameWithThresholdIsARangeDynamization()
        {
            var args = Args("BackColor");
            args.Threshold = "100";
            args.ValueAbove = "red";
            var plan = TiaOpennessHmiUnifiedOperations.PlanTagBinding(args);
            Assert.AreEqual(HmiTagBindingPlan.DynamizationBinding, plan.Binding);
            Assert.AreEqual("BackColor", plan.PropertyName);
            Assert.AreEqual(HmiTagBindingPlan.Range, plan.EvaluationType);
            Assert.IsTrue(plan.UsesThreshold);
            Assert.AreEqual(2, plan.Derived.Count, string.Join(" | ", plan.Derived));
        }

        [TestMethod]
        public void ProcessValueBindingWithBackColorRangeIsRejectedWithTheCorrectedCall()
        {
            // The exact call of that MCP client session.
            var args = Args("BackColor", "processValue");
            args.EvaluationType = "range";
            args.RangeEntries = "[{\"from\":0,\"to\":100,\"value\":\"0xFFC0C0C0\"},{\"from\":101,\"to\":65535,\"value\":\"0xFFFF0000\"}]";
            var ex = PlanFails(args);
            Assert.AreEqual(McpErrorCodes.InvalidArgument, ex.Code);
            StringAssert.Contains(ex.Message, "propertyName BackColor");
            StringAssert.Contains(ex.Message, "Nothing was changed");
            var call = SuggestedCall(ex);
            Assert.AreEqual("dynamization", call["binding"]);
            Assert.AreEqual("BackColor", call["propertyName"]);
            Assert.AreEqual(args.RangeEntries, call["rangeEntries"]);
            Assert.AreEqual("Level", call["tagName"]);

            // The suggested call itself is accepted.
            var corrected = Args(call["propertyName"], call["binding"]);
            corrected.EvaluationType = call["evaluationType"];
            corrected.RangeEntries = call["rangeEntries"];
            Assert.AreEqual(HmiTagBindingPlan.Range, TiaOpennessHmiUnifiedOperations.PlanTagBinding(corrected).EvaluationType);
        }

        [TestMethod]
        public void ContradictionsAndMissingPartsAreRejected()
        {
            var two = Args("BackColor");
            two.RangeEntries = "[]";
            two.ColorTrue = "red";
            StringAssert.Contains(PlanFails(two).Message, "only one way");

            var wrongEvaluation = Args("BackColor");
            wrongEvaluation.EvaluationType = "singleBit";
            wrongEvaluation.Threshold = "100";
            wrongEvaluation.ValueAbove = "red";
            StringAssert.Contains(PlanFails(wrongEvaluation).Message, "does not fit");

            var rangeWithoutBands = Args("BackColor");
            rangeWithoutBands.EvaluationType = "range";
            StringAssert.Contains(PlanFails(rangeWithoutBands).Hint, "threshold 100");

            var thresholdWithoutValue = Args("BackColor");
            thresholdWithoutValue.Threshold = "100";
            StringAssert.Contains(PlanFails(thresholdWithoutValue).Message, "valueAbove");

            var dynamizationWithoutProperty = Args(binding: "dynamization");
            StringAssert.Contains(PlanFails(dynamizationWithoutProperty).Message, "needs propertyName");

            StringAssert.Contains(PlanFails(Args(binding: "colour")).Message, "valid: processValue, dynamization, pressedState");
            var unknownEvaluation = Args("BackColor");
            unknownEvaluation.EvaluationType = "gradient";
            StringAssert.Contains(PlanFails(unknownEvaluation).Message, "valid: direct, singleBit, range");
        }

        [TestMethod]
        public void ColorsAcceptHexHashAndNames()
        {
            Assert.AreEqual("0xFFFF0000", TiaOpennessHmiUnifiedOperations.NormalizeColorValue("red", "valueAbove"));
            Assert.AreEqual("0xFF00AA00", TiaOpennessHmiUnifiedOperations.NormalizeColorValue("#00aa00", "valueAbove"));
            Assert.AreEqual("0x80FF0000", TiaOpennessHmiUnifiedOperations.NormalizeColorValue("0x80ff0000", "valueAbove"));
            Assert.AreEqual("0xFF123456", TiaOpennessHmiUnifiedOperations.NormalizeColorValue("0x123456", "valueAbove"));
            var ex = Assert.ThrowsException<TiaMcpException>(() => TiaOpennessHmiUnifiedOperations.NormalizeColorValue("rot", "valueAbove"));
            StringAssert.Contains(ex.Message, "is no color");
            StringAssert.Contains(ex.Hint, "0xAARRGGBB");
        }

        [TestMethod]
        public void ThresholdCoversTheWholeIntRange()
        {
            var range = TiaOpennessHmiUnifiedOperations.NumericRangeOf("Int");
            var entries = TiaOpennessHmiUnifiedOperations.ThresholdEntries(100, "0xFFFF0000", "0xFFFFFFFF", range);
            Assert.AreEqual(2, entries.Count);
            Assert.AreEqual(-32768, entries[0].From);
            Assert.AreEqual(100, entries[0].To);
            Assert.AreEqual("0xFFFFFFFF", entries[0].Value);
            Assert.AreEqual(101, entries[1].From);
            Assert.AreEqual(32767, entries[1].To);
            Assert.AreEqual("0xFFFF0000", entries[1].Value);

            var real = TiaOpennessHmiUnifiedOperations.ThresholdEntries(12.5, "true", null, TiaOpennessHmiUnifiedOperations.NumericRangeOf("Real"));
            Assert.AreEqual(1, real.Count);
            // TIA stores band limits as whole numbers, also for Real tags.
            Assert.AreEqual(13, real[0].From);

            Assert.ThrowsException<TiaMcpException>(() => TiaOpennessHmiUnifiedOperations.ThresholdEntries(40000, "red", null, range));
            Assert.IsNull(TiaOpennessHmiUnifiedOperations.NumericRangeOf("Bool"));
        }

        [TestMethod]
        public void BandsAreClippedToTheDataTypeAndGapsReported()
        {
            // The bands of that MCP client session on an Int tag: 65535 is beyond Int, negative values are uncovered.
            var parsed = HmiUnifiedRangeMapping.ParseRangeEntriesJson(
                "[{\"from\":0,\"to\":100,\"value\":\"0xFFC0C0C0\"},{\"from\":101,\"to\":65535,\"value\":\"0xFFFF0000\"}]");
            var notices = new List<string>();
            var fitted = TiaOpennessHmiUnifiedOperations.FitRangeEntriesToType(
                parsed, TiaOpennessHmiUnifiedOperations.NumericRangeOf("Int"), "WertWert1", "BackColor", notices);
            Assert.AreEqual(32767, fitted[1].To);
            Assert.AreEqual(2, notices.Count, string.Join(" | ", notices));
            StringAssert.Contains(notices[0], "clipped to [101, 32767]");
            StringAssert.Contains(notices[1], "-32768 .. -1");

            var outside = HmiUnifiedRangeMapping.ParseRangeEntriesJson("[{\"from\":40000,\"to\":50000,\"value\":\"red\"}]");
            var ex = Assert.ThrowsException<TiaMcpException>(() => TiaOpennessHmiUnifiedOperations.FitRangeEntriesToType(
                outside, TiaOpennessHmiUnifiedOperations.NumericRangeOf("Int"), "WertWert1", "BackColor", new List<string>()));
            StringAssert.Contains(ex.Message, "never applies");
        }

        [TestMethod]
        public void ColorAndTextAreAliasesOfTheRangeValue()
        {
            var parsed = HmiUnifiedRangeMapping.ParseRangeEntriesJson(
                "[{\"from\":0,\"to\":99,\"text\":\"Low\"},{\"from\":100,\"to\":32767,\"color\":\"#FF0000\"}]");
            Assert.AreEqual("Low", parsed[0].Value);
            Assert.AreEqual("#FF0000", parsed[1].Value);

            var ex = Assert.ThrowsException<System.FormatException>(() => HmiUnifiedRangeMapping.ParseRangeEntriesJson("[{\"from\":0,\"to\":1}]"));
            StringAssert.Contains(ex.Message, "alias color or text");
        }

        [TestMethod]
        public void DynamizationIsDescribedInOneSentence()
        {
            var range = new Dictionary<string, object>
            {
                ["propertyName"] = "BackColor",
                ["dynamizationType"] = "Tag",
                ["tag"] = "WertWert1",
                ["conditionType"] = "Range",
                ["entries"] = new List<object>
                {
                    new Dictionary<string, object> { ["from"] = -32768.0, ["to"] = 100.0, ["value"] = "0xFFFFFFFF" },
                    new Dictionary<string, object> { ["from"] = 101.0, ["to"] = 32767.0, ["value"] = "0xFFFF0000" }
                }
            };
            Assert.AreEqual(
                "BackColor of 'IO1' follows tag 'WertWert1' (Range): -32768 .. 100 -> 0xFFFFFFFF, 101 .. 32767 -> 0xFFFF0000.",
                TiaOpennessHmiUnifiedOperations.DescribeDynamizationText("IO1", range));

            // As read back live from a ForeColor single-bit dynamization with bitPosition 3.
            var bit = new Dictionary<string, object>
            {
                ["propertyName"] = "ForeColor",
                ["dynamizationType"] = "Tag",
                ["tag"] = "WertWert1",
                ["conditionType"] = "Singlebit",
                ["entries"] = new List<object>
                {
                    new Dictionary<string, object> { ["condition"] = 0L, ["value"] = "0xFF808080" },
                    new Dictionary<string, object> { ["condition"] = 8L, ["value"] = "0xFF00AA00" }
                }
            };
            Assert.AreEqual(
                "ForeColor of 'IO1' follows tag 'WertWert1' (Singlebit): bit off -> 0xFF808080, bit 3 on -> 0xFF00AA00.",
                TiaOpennessHmiUnifiedOperations.DescribeDynamizationText("IO1", bit));

            // With the Relevant mask read back (UInt64), the "bit off" entry names its bit.
            var bitWithRelevant = new Dictionary<string, object>(bit)
            {
                ["entries"] = new List<object>
                {
                    new Dictionary<string, object> { ["condition"] = 0UL, ["relevant"] = 8UL, ["value"] = "0xFF808080" },
                    new Dictionary<string, object> { ["condition"] = 8UL, ["relevant"] = 8UL, ["value"] = "0xFF00AA00" }
                }
            };
            Assert.AreEqual(
                "ForeColor of 'IO1' follows tag 'WertWert1' (Singlebit): bit 3 off -> 0xFF808080, bit 3 on -> 0xFF00AA00.",
                TiaOpennessHmiUnifiedOperations.DescribeDynamizationText("IO1", bitWithRelevant));

            var processValue = new Dictionary<string, object> { ["propertyName"] = "ProcessValue", ["dynamizationType"] = "Tag", ["tag"] = "WertWert1" };
            Assert.AreEqual(
                "ProcessValue of 'IO1' follows tag 'WertWert1' (the tag value is shown).",
                TiaOpennessHmiUnifiedOperations.DescribeDynamizationText("IO1", processValue));
        }

        [TestMethod]
        public void SingleBitNumberReadsMasksOfEveryWidth()
        {
            Assert.AreEqual(-1, TiaOpennessHmiUnifiedOperations.SingleBitNumber(0UL));
            Assert.AreEqual(3, TiaOpennessHmiUnifiedOperations.SingleBitNumber(8UL));
            Assert.AreEqual(63, TiaOpennessHmiUnifiedOperations.SingleBitNumber(long.MinValue));
            Assert.AreEqual(63, TiaOpennessHmiUnifiedOperations.SingleBitNumber(1UL << 63));
            Assert.AreEqual(-2, TiaOpennessHmiUnifiedOperations.SingleBitNumber(20UL), "Several bits are no single bit.");
            Assert.AreEqual(-2, TiaOpennessHmiUnifiedOperations.SingleBitNumber(null));
        }

        [TestMethod]
        public void BindingIsNoLongerRequired()
        {
            var op = McpToolRegistry.Tools.Single(t => t.Name == "TiaHmiUnified").Operations
                .Single(o => o.Operation == "itemBindTag" && o.ObjectKind == "screen");
            CollectionAssert.DoesNotContain(op.Required.ToList(), "binding");
            CollectionAssert.IsSubsetOf(new[] { "threshold", "valueAbove", "valueBelow" }, op.Parameters.Select(p => p.Name).ToList());
            Assert.IsTrue(McpToolRegistry.Tools.Single(t => t.Name == "TiaHmiUnified").Operations.Any(o => o.Operation == "itemUnbind" && o.Destructive));
        }
    }
}
