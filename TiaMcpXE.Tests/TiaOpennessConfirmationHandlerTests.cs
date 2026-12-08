// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using TiaMcpXE.Bridge;

namespace TiaMcpXE.Tests
{
    [TestClass]
    public sealed class TiaOpennessConfirmationHandlerTests
    {
        /// <summary>Mirrors V21 <c>Siemens.Engineering.ConfirmationResult</c> (sequential values).</summary>
        private enum MockConfirmationResult
        {
            Ok = 0,
            Yes = 1,
            YesToAll = 2,
            Abort = 3,
            Retry = 4,
            Ignore = 5,
            No = 6,
            NoToAll = 7,
            Cancel = 8
        }

        /// <summary>Mirrors V21 <c>Siemens.Engineering.ConfirmationChoices</c> (bit flags, numbered differently).</summary>
        [Flags]
        private enum MockConfirmationChoices
        {
            None = 0,
            Ok = 1,
            Yes = 2,
            YesToAll = 4,
            Abort = 8,
            Retry = 16,
            Ignore = 32,
            No = 64,
            NoToAll = 128,
            Cancel = 256
        }

        private sealed class MockConfirmationEventArgs
        {
            public MockConfirmationChoices Choices { get; set; }
            public MockConfirmationResult Result { get; set; } = MockConfirmationResult.Cancel;
            public bool IsHandled { get; set; }
            public string Text { get; set; }
        }

        [TestMethod]
        public void TryHandleConfirmationEvent_SetsOkWhenAvailable()
        {
            var handler = CreateHandlerWithMockEnum(out var options);
            var args = new MockConfirmationEventArgs
            {
                Choices = MockConfirmationChoices.Ok | MockConfirmationChoices.Cancel,
                Text = "Safety permission missing"
            };

            var handled = handler.TryHandleConfirmationEvent(args, out var resultName);

            Assert.IsTrue(handled);
            Assert.AreEqual("OK", resultName);
            Assert.IsTrue(args.IsHandled);
            Assert.AreEqual(MockConfirmationResult.Ok, args.Result);
            Assert.AreEqual(1, handler.EventsHandled);
        }

        [TestMethod]
        public void TryHandleConfirmationEvent_FallsBackWhenPreferredUnavailable()
        {
            var handler = CreateHandlerWithMockEnum(out var options);
            options.ConfirmationPreferredResult = "Yes";
            var args = new MockConfirmationEventArgs
            {
                Choices = MockConfirmationChoices.Ok | MockConfirmationChoices.Cancel
            };

            var handled = handler.TryHandleConfirmationEvent(args, out var resultName);

            Assert.IsTrue(handled);
            Assert.AreEqual("OK", resultName);
            Assert.AreEqual(MockConfirmationResult.Ok, args.Result);
        }

        [TestMethod]
        public void TryHandleConfirmationEvent_DoesNotAnswerOkWhenOnlyYesNoOffered()
        {
            var handler = CreateHandlerWithMockEnum(out _);
            var args = new MockConfirmationEventArgs
            {
                Choices = MockConfirmationChoices.Yes | MockConfirmationChoices.No
            };

            var handled = handler.TryHandleConfirmationEvent(args, out var resultName);

            Assert.IsTrue(handled);
            Assert.AreEqual("Yes", resultName);
            Assert.AreEqual(MockConfirmationResult.Yes, args.Result);
        }

        [TestMethod]
        public void TryHandleConfirmationEvent_MapsPreferredNameToFlagOfSameName()
        {
            var handler = CreateHandlerWithMockEnum(out var options);
            options.ConfirmationPreferredResult = "No";
            var args = new MockConfirmationEventArgs
            {
                // Yes (2) and YesToAll (4) carry the numeric value of ConfirmationResult.No (6); they must not match.
                Choices = MockConfirmationChoices.Yes | MockConfirmationChoices.YesToAll | MockConfirmationChoices.Cancel
            };

            var handled = handler.TryHandleConfirmationEvent(args, out var resultName);

            Assert.IsTrue(handled);
            Assert.AreEqual("Yes", resultName);
            Assert.AreEqual(MockConfirmationResult.Yes, args.Result);
        }

        [TestMethod]
        public void TryHandleConfirmationEvent_CancelPreferenceUsesCancelFlag()
        {
            var handler = CreateHandlerWithMockEnum(out var options);
            options.ConfirmationPreferredResult = "Cancel";
            var args = new MockConfirmationEventArgs
            {
                Choices = MockConfirmationChoices.Ok | MockConfirmationChoices.Cancel
            };

            var handled = handler.TryHandleConfirmationEvent(args, out var resultName);

            Assert.IsTrue(handled);
            Assert.AreEqual("Cancel", resultName);
            Assert.AreEqual(MockConfirmationResult.Cancel, args.Result);
        }

        [TestMethod]
        public void TryHandleConfirmationEvent_DoesNotHandleWhenNoMatchingChoice()
        {
            var handler = CreateHandlerWithMockEnum(out _);
            var args = new MockConfirmationEventArgs
            {
                Choices = MockConfirmationChoices.None
            };

            var handled = handler.TryHandleConfirmationEvent(args, out _);

            Assert.IsFalse(handled);
            Assert.IsFalse(args.IsHandled);
        }

        [TestMethod]
        public void TryHandleConfirmationEvent_SkipsWhenAlreadyHandled()
        {
            var handler = CreateHandlerWithMockEnum(out _);
            var args = new MockConfirmationEventArgs
            {
                Choices = MockConfirmationChoices.Ok,
                IsHandled = true
            };

            var handled = handler.TryHandleConfirmationEvent(args, out _);
            Assert.IsFalse(handled);
        }

        [TestMethod]
        public void ConfirmationEvent_OutsideMcpCall_IsLeftToTheUser()
        {
            var handler = CreateHandlerWithMockEnum(out _);
            SetPrivateField(handler, "_callActive", false);
            var raise = typeof(TiaOpennessConfirmationHandler)
                .GetMethod("OnConfirmationGeneric", BindingFlags.NonPublic | BindingFlags.Instance)
                .MakeGenericMethod(typeof(MockConfirmationEventArgs));

            var fromUi = new MockConfirmationEventArgs
            {
                Choices = MockConfirmationChoices.Ok | MockConfirmationChoices.Cancel,
                Text = "Do you really want to delete the selected objects?"
            };
            raise.Invoke(handler, new object[] { null, fromUi });
            Assert.IsFalse(fromUi.IsHandled);
            Assert.AreEqual(0, handler.EventsHandled);
            StringAssert.Contains(handler.LastEvent, "left to the user");

            handler.BeginCall();
            var fromCall = new MockConfirmationEventArgs
            {
                Choices = MockConfirmationChoices.Ok | MockConfirmationChoices.Cancel
            };
            raise.Invoke(handler, new object[] { null, fromCall });
            Assert.IsTrue(fromCall.IsHandled);
            Assert.AreEqual(MockConfirmationResult.Ok, fromCall.Result);
        }

        private sealed class MockNotificationEventArgs
        {
            public bool IsHandled { get; set; }
            public string Text { get; set; }
            public string Caption { get; set; }
        }

        private sealed class MockNotificationWithoutIsHandled
        {
            public string Text { get; set; }
        }

        [TestMethod]
        public void TryHandleNotificationEvent_SetsIsHandled()
        {
            var handler = new TiaOpennessConfirmationHandler();
            var args = new MockNotificationEventArgs
            {
                Text = "Safety permission missing"
            };

            var handled = handler.TryHandleNotificationEvent(args);

            Assert.IsTrue(handled);
            Assert.IsTrue(args.IsHandled);
            Assert.AreEqual(1, handler.EventsHandled);
        }

        [TestMethod]
        public void TryHandleNotificationEvent_SkipsWhenAlreadyHandled()
        {
            var handler = new TiaOpennessConfirmationHandler();
            var args = new MockNotificationEventArgs
            {
                IsHandled = true,
                Text = "Already handled"
            };

            var handled = handler.TryHandleNotificationEvent(args);

            Assert.IsFalse(handled);
            Assert.AreEqual(0, handler.EventsHandled);
        }

        [TestMethod]
        public void TryHandleNotificationEvent_ReturnsFalseWhenIsHandledNotWritable()
        {
            var handler = new TiaOpennessConfirmationHandler();
            var args = new MockNotificationWithoutIsHandled
            {
                Text = "Cannot ack"
            };

            var handled = handler.TryHandleNotificationEvent(args);

            Assert.IsFalse(handled);
            Assert.AreEqual(0, handler.EventsHandled);
        }

        private static TiaOpennessConfirmationHandler CreateHandlerWithMockEnum(out TiaConnectOptions options)
        {
            options = new TiaConnectOptions
            {
                WithUserInterface = true,
                ConfirmationAutoAcknowledge = true,
                ConfirmationPreferredResult = "OK"
            };

            var handler = new TiaOpennessConfirmationHandler();
            SetPrivateField(handler, "_options", options);
            SetPrivateField(handler, "_confirmationResultType", typeof(MockConfirmationResult));
            return handler;
        }

        private static void SetPrivateField(object target, string fieldName, object value)
        {
            var field = target.GetType().GetField(fieldName, BindingFlags.NonPublic | BindingFlags.Instance);
            field.SetValue(target, value);
        }
    }
}
