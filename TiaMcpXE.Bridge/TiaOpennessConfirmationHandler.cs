// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Threading;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Registers on <c>TiaPortal.Confirmation</c> and <c>TiaPortal.Notification</c> (Openness) to auto-acknowledge
    /// system dialogs during MCP calls. Reflection-only; no compile-time reference to <c>Siemens.Engineering</c>.
    /// The handlers are subscribed only between <see cref="BeginCall"/> and <see cref="EndCall"/>: Openness delivers an
    /// event to a subscribed client only while that client is inside an Openness call, and TIA waits for the answer, so a
    /// subscription while the bridge is idle blocks the TIA UI on every dialog the user raises (e.g. a delete prompt).
    /// Events that still arrive outside an MCP call are left to the user.
    /// </summary>
    public sealed class TiaOpennessConfirmationHandler
    {
        private readonly object _sync = new object();
        private bool _callActive;
        private int _callDepth;
        private bool _subscribed;
        private object _portal;
        private Assembly _opennessAssembly;
        private Type _confirmationResultType;
        private TiaConnectOptions _options;
        private Action<string> _log;
        private EventInfo _confirmationEvent;
        private Delegate _confirmationDelegate;
        private EventInfo _notificationEvent;
        private Delegate _notificationDelegate;
        private int _eventsHandled;
        private string _lastEvent;
        private DateTime? _lastEventUtc;

        public bool IsAttached { get; private set; }

        /// <summary>Kind, outcome and message of the most recent Confirmation/Notification event (diagnostics), or null.</summary>
        public string LastEvent
        {
            get
            {
                lock (_sync)
                {
                    return _lastEvent;
                }
            }
        }

        /// <summary>UTC time of the most recent Confirmation/Notification event, or null.</summary>
        public DateTime? LastEventUtc
        {
            get
            {
                lock (_sync)
                {
                    return _lastEventUtc;
                }
            }
        }

        public int EventsHandled
        {
            get
            {
                lock (_sync)
                {
                    return _eventsHandled;
                }
            }
        }

        /// <summary>
        /// Prepares <c>Confirmation</c> and <c>Notification</c> handlers for the given portal instance; they are subscribed
        /// right away inside an MCP call, otherwise at the next <see cref="BeginCall"/>.
        /// No-op when auto-ack is disabled or the Confirmation event is missing.
        /// </summary>
        public void Attach(object tiaPortalInstance, Assembly opennessAssembly, TiaConnectOptions options, Action<string> log)
        {
            if (tiaPortalInstance == null)
            {
                throw new ArgumentNullException(nameof(tiaPortalInstance));
            }

            if (opennessAssembly == null)
            {
                throw new ArgumentNullException(nameof(opennessAssembly));
            }

            options = options ?? new TiaConnectOptions();
            var sink = log ?? (_ => { });

            DetachInternal();

            if (!options.GetEffectiveConfirmationAutoAcknowledge())
            {
                sink("Confirmation auto-ack: disabled (set TIA_OPENNESS_NO_CONFIRMATION=1 to keep off).");
                return;
            }

            _portal = tiaPortalInstance;
            _opennessAssembly = opennessAssembly;
            _options = options;
            _log = sink;
            _confirmationResultType = ResolveConfirmationResultType(opennessAssembly);

            if (_confirmationResultType == null)
            {
                sink("Confirmation auto-ack: ConfirmationResult type not found in Openness assembly; handler not attached.");
                return;
            }

            var portalType = tiaPortalInstance.GetType();
            _confirmationEvent = portalType.GetEvent("Confirmation", BindingFlags.Public | BindingFlags.Instance);
            if (_confirmationEvent == null)
            {
                sink("Confirmation auto-ack: TiaPortal.Confirmation event not found; handler not attached.");
                return;
            }

            var handlerMethod = GetType().GetMethod(
                nameof(OnConfirmationGeneric),
                BindingFlags.NonPublic | BindingFlags.Instance);
            var eventArgsType = _confirmationEvent.EventHandlerType.GetMethod("Invoke").GetParameters()[1].ParameterType;
            var closedHandler = handlerMethod.MakeGenericMethod(eventArgsType);
            _confirmationDelegate = Delegate.CreateDelegate(_confirmationEvent.EventHandlerType, this, closedHandler);

            _notificationEvent = portalType.GetEvent("Notification", BindingFlags.Public | BindingFlags.Instance);
            if (_notificationEvent != null)
            {
                var notificationMethod = GetType().GetMethod(
                    nameof(OnNotificationGeneric),
                    BindingFlags.NonPublic | BindingFlags.Instance);
                var notificationArgsType = _notificationEvent.EventHandlerType.GetMethod("Invoke").GetParameters()[1].ParameterType;
                var closedNotification = notificationMethod.MakeGenericMethod(notificationArgsType);
                _notificationDelegate = Delegate.CreateDelegate(_notificationEvent.EventHandlerType, this, closedNotification);
            }

            IsAttached = true;
            if (_callActive)
            {
                Subscribe();
            }

            sink(
                "Confirmation and Notification auto-ack: attached (preferred="
                + options.GetEffectiveConfirmationPreferredResult()
                + "; subscribed only during MCP calls; set TIA_OPENNESS_NO_CONFIRMATION=1 to disable).");
        }

        /// <summary>Unsubscribes from portal events.</summary>
        public void Detach()
        {
            DetachInternal();
        }

        /// <summary>An MCP call starts on the STA: subscribe so dialogs raised by the call are answered.</summary>
        public void BeginCall()
        {
            _callDepth++;
            _callActive = true;
            if (IsAttached && !_subscribed)
            {
                Subscribe();
            }
        }

        /// <summary>
        /// The MCP call ended: unsubscribe so TIA shows later dialogs to the user instead of waiting for the idle bridge.
        /// The call flag drops first, so an event delivered during the unsubscribe is left to the user. A read that ran
        /// inside a running call (TiaOpennessStaThread.RunQueuedReadOnlyCalls) leaves the subscription to the outer call.
        /// </summary>
        public void EndCall()
        {
            if (_callDepth > 0)
            {
                _callDepth--;
            }

            if (_callDepth > 0)
            {
                return;
            }

            _callActive = false;
            if (_subscribed)
            {
                Unsubscribe();
            }
        }

        private void Subscribe()
        {
            try
            {
                _confirmationEvent.AddEventHandler(_portal, _confirmationDelegate);
                if (_notificationEvent != null && _notificationDelegate != null)
                {
                    _notificationEvent.AddEventHandler(_portal, _notificationDelegate);
                }

                _subscribed = true;
            }
            catch (Exception ex)
            {
                _log?.Invoke("Confirmation auto-ack: subscribing failed: " + ex.Message);
            }
        }

        private void Unsubscribe()
        {
            _subscribed = false;
            try
            {
                _confirmationEvent?.RemoveEventHandler(_portal, _confirmationDelegate);
                if (_notificationEvent != null && _notificationDelegate != null)
                {
                    _notificationEvent.RemoveEventHandler(_portal, _notificationDelegate);
                }
            }
            catch (Exception ex)
            {
                _log?.Invoke("Confirmation auto-ack: unsubscribing failed: " + ex.Message);
            }
        }

        internal bool TryHandleConfirmationEvent(object eventArgs, out string handledResultName)
        {
            handledResultName = null;
            if (eventArgs == null || _confirmationResultType == null || _options == null)
            {
                return false;
            }

            if (GetBoolProperty(eventArgs, "IsHandled"))
            {
                return false;
            }

            var choicesObject = GetPropertyValue(eventArgs, "Choices");
            if (choicesObject == null)
            {
                return false;
            }

            // ConfirmationChoices is a flags enum (Ok=1, Yes=2, ...) while ConfirmationResult is sequential (Ok=0, Yes=1, ...):
            // the two are matched by member name, never by numeric value.
            var resultType = ResolveResultPropertyType(eventArgs) ?? _confirmationResultType;
            var preferenceOrder = TiaOpennessConfirmationResultResolver.BuildPreferenceOrder(
                _options.GetEffectiveConfirmationPreferredResult());
            foreach (var resultName in preferenceOrder)
            {
                if (!HasChoice(choicesObject, resultName))
                {
                    continue;
                }

                if (!TryParseEnumMember(resultType, resultName, out var candidate))
                {
                    continue;
                }

                SetPropertyValue(eventArgs, "IsHandled", true);
                SetPropertyValue(eventArgs, "Result", candidate);
                handledResultName = resultName;
                lock (_sync)
                {
                    _eventsHandled++;
                }

                return true;
            }

            return false;
        }

        internal bool TryHandleNotificationEvent(object eventArgs)
        {
            if (eventArgs == null)
            {
                return false;
            }

            if (GetBoolProperty(eventArgs, "IsHandled"))
            {
                return false;
            }

            if (!TrySetPropertyValue(eventArgs, "IsHandled", true))
            {
                return false;
            }

            lock (_sync)
            {
                _eventsHandled++;
            }

            return true;
        }

        /// <summary>True when the event did not come from an MCP call; it is logged and left to the TIA UI.</summary>
        private bool LeaveToUser(string kind, object eventArgs)
        {
            if (_callActive)
            {
                return false;
            }

            Report(kind + " left to the user (no MCP call running): | " + TryGetEventMessage(eventArgs));
            return true;
        }

        private void OnConfirmationGeneric<TEventArgs>(object sender, TEventArgs eventArgs)
        {
            try
            {
                if (LeaveToUser("Confirmation", eventArgs))
                {
                    return;
                }

                if (TryHandleConfirmationEvent(eventArgs, out var handledResult))
                {
                    Report(
                        "Confirmation auto-ack: "
                        + handledResult
                        + " | "
                        + TryGetEventMessage(eventArgs));
                    return;
                }

                var choicesObject = GetPropertyValue(eventArgs, "Choices");
                Report(
                    "Confirmation not handled (no matching choice): "
                    + (choicesObject?.ToString() ?? "?")
                    + " | "
                    + TryGetEventMessage(eventArgs));
            }
            catch (Exception ex)
            {
                Report("Confirmation handler error: " + ex.Message);
            }
        }

        private void OnNotificationGeneric<TEventArgs>(object sender, TEventArgs eventArgs)
        {
            try
            {
                if (LeaveToUser("Notification", eventArgs))
                {
                    return;
                }

                if (TryHandleNotificationEvent(eventArgs))
                {
                    Report("Notification auto-ack: | " + TryGetEventMessage(eventArgs));
                    return;
                }

                if (GetBoolProperty(eventArgs, "IsHandled"))
                {
                    return;
                }

                Report("Notification not handled: | " + TryGetEventMessage(eventArgs));
            }
            catch (Exception ex)
            {
                Report("Notification not handled: " + ex.Message + " | " + TryGetEventMessage(eventArgs));
            }
        }

        /// <summary>Logs an event outcome and keeps it (with the delivering thread) as <see cref="LastEvent"/>.</summary>
        private void Report(string message)
        {
            var thread = Thread.CurrentThread;
            var entry = message + " [thread " + (thread.Name ?? thread.ManagedThreadId.ToString(CultureInfo.InvariantCulture)) + "]";
            lock (_sync)
            {
                _lastEvent = entry;
                _lastEventUtc = DateTime.UtcNow;
            }

            _log?.Invoke(entry);
        }

        private void DetachInternal()
        {
            lock (_sync)
            {
                if (_subscribed && _portal != null)
                {
                    Unsubscribe();
                }

                _portal = null;
                _opennessAssembly = null;
                _confirmationResultType = null;
                _options = null;
                _log = null;
                _subscribed = false;
                _confirmationEvent = null;
                _confirmationDelegate = null;
                _notificationEvent = null;
                _notificationDelegate = null;
                IsAttached = false;
            }
        }

        private static Type ResolveConfirmationResultType(Assembly opennessAssembly)
        {
            var direct = opennessAssembly.GetType("Siemens.Engineering.ConfirmationResult", false);
            if (direct != null && direct.IsEnum)
            {
                return direct;
            }

            foreach (var type in opennessAssembly.GetExportedTypes())
            {
                if (type.IsEnum && string.Equals(type.Name, "ConfirmationResult", StringComparison.Ordinal))
                {
                    return type;
                }
            }

            return null;
        }

        private static Type ResolveResultPropertyType(object eventArgs)
        {
            var property = eventArgs.GetType().GetProperty("Result", BindingFlags.Public | BindingFlags.Instance);
            return property != null && property.PropertyType.IsEnum ? property.PropertyType : null;
        }

        /// <summary>Resolves the member of <paramref name="enumType"/> whose name equals <paramref name="name"/> (case-insensitive).</summary>
        private static bool TryParseEnumMember(Type enumType, string name, out object value)
        {
            value = null;
            if (enumType == null || !enumType.IsEnum || string.IsNullOrWhiteSpace(name))
            {
                return false;
            }

            var trimmed = name.Trim();
            foreach (var memberName in Enum.GetNames(enumType))
            {
                if (string.Equals(memberName, trimmed, StringComparison.OrdinalIgnoreCase))
                {
                    value = Enum.Parse(enumType, memberName);
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// True when the <c>ConfirmationChoices</c> flags contain the flag named like the result <paramref name="resultName"/>.
        /// The flag is looked up by name in the choices enum; a zero flag (e.g. <c>None</c>) never counts as offered.
        /// </summary>
        private static bool HasChoice(object choicesObject, string resultName)
        {
            if (choicesObject == null)
            {
                return false;
            }

            var choicesType = choicesObject.GetType();
            if (!TryParseEnumMember(choicesType, resultName, out var flag))
            {
                return false;
            }

            var flagValue = Convert.ToInt64(flag, CultureInfo.InvariantCulture);
            if (flagValue == 0)
            {
                return false;
            }

            var choicesValue = Convert.ToInt64(choicesObject, CultureInfo.InvariantCulture);
            return (choicesValue & flagValue) == flagValue;
        }

        private static bool GetBoolProperty(object instance, string propertyName)
        {
            var value = GetPropertyValue(instance, propertyName);
            return value is bool boolValue && boolValue;
        }

        private static object GetPropertyValue(object instance, string propertyName)
        {
            if (instance == null)
            {
                return null;
            }

            var property = instance.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
            return property?.GetValue(instance, null);
        }

        private static string TryGetEventMessage(object eventArgs)
        {
            if (eventArgs == null)
            {
                return string.Empty;
            }

            foreach (var propertyName in new[] { "Text", "Message", "Caption", "Title" })
            {
                var value = GetPropertyValue(eventArgs, propertyName);
                if (value != null)
                {
                    var text = value.ToString();
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        return text.Trim();
                    }
                }
            }

            return eventArgs.ToString();
        }

        private static void SetPropertyValue(object instance, string propertyName, object value)
        {
            if (!TrySetPropertyValue(instance, propertyName, value))
            {
                throw new InvalidOperationException("Property '" + propertyName + "' is not writable on " + instance.GetType().Name + ".");
            }
        }

        private static bool TrySetPropertyValue(object instance, string propertyName, object value)
        {
            var property = instance.GetType().GetProperty(propertyName, BindingFlags.Public | BindingFlags.Instance);
            if (property == null || !property.CanWrite)
            {
                return false;
            }

            property.SetValue(instance, value, null);
            return true;
        }
    }
}
