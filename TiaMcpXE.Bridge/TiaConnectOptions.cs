// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Options for <see cref="TiaBridgeService.ConnectAsync"/>.
    /// </summary>
    public sealed class TiaConnectOptions
    {
        /// <summary>When true, TIA Portal is started with UI (default for interactive use).</summary>
        public bool WithUserInterface { get; set; } = true;

        /// <summary>
        /// When not <see cref="TiaOpennessAccessDialogAction.None"/>, a background task uses Windows UI Automation
        /// (and Win32 fallback) to find the "Openness Zugriff" / "Openness access" window and click the chosen button.
        /// </summary>
        public TiaOpennessAccessDialogAction OpennessAccessDialog { get; set; } = TiaOpennessAccessDialogAction.None;

        /// <summary>
        /// Legacy timeout setting for dialog handling (default 90 s). The current watcher runs continuously
        /// while connected and stops on disconnect/dispose.
        /// </summary>
        public TimeSpan OpennessAccessDialogTimeout { get; set; } = TimeSpan.FromSeconds(90);

        /// <summary>Delay between scan attempts during active connect/open phases (default 750 ms).</summary>
        public TimeSpan OpennessAccessDialogPollInterval { get; set; } = TimeSpan.FromMilliseconds(750);

        /// <summary>Delay between scan attempts when no connect/open is in progress (default 3000 ms).</summary>
        public TimeSpan OpennessAccessDialogIdlePollInterval { get; set; } = TimeSpan.FromMilliseconds(3000);

        /// <summary>Window during which the watcher remains in active polling after the last connect/open trigger (default 60 s).</summary>
        public TimeSpan OpennessAccessDialogActiveWindow { get; set; } = TimeSpan.FromSeconds(60);

        /// <summary>
        /// When true, the bridge registers on Openness <c>TiaPortal.Confirmation</c> to auto-acknowledge system dialogs
        /// during MCP calls (default true; effective only with UI unless explicitly enabled for headless).
        /// </summary>
        public bool ConfirmationAutoAcknowledge { get; set; } = true;

        /// <summary>Preferred Openness ConfirmationResult name (OK, Yes, Cancel, No). Fallback chain applies when unavailable.</summary>
        public string ConfirmationPreferredResult { get; set; } = "OK";

        /// <summary>
        /// Effective auto-dismiss for connect: <see cref="OpennessAccessDialog"/>, which only the development switch
        /// <c>TIA_OPENNESS_AUTO_DISMISS=1</c> (or <c>TIA_OPENNESS_DISMISS_REMEMBER=1</c>) sets; otherwise none, so the user
        /// answers the "Openness access" security dialog. <c>TIA_OPENNESS_NO_AUTO_DISMISS=1</c> always switches it off.
        /// </summary>
        public TiaOpennessAccessDialogAction GetEffectiveOpennessAccessDialogAction()
        {
            var off = Environment.GetEnvironmentVariable("TIA_OPENNESS_NO_AUTO_DISMISS");
            if (string.Equals(off, "1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(off, "true", StringComparison.OrdinalIgnoreCase))
            {
                return TiaOpennessAccessDialogAction.None;
            }

            // Confirming the Siemens security dialog on the user's behalf is a development aid only.
            return OpennessAccessDialog;
        }

        /// <summary>
        /// Effective Confirmation auto-ack: disabled when <c>TIA_OPENNESS_NO_CONFIRMATION=1</c>, when
        /// <see cref="ConfirmationAutoAcknowledge"/> is false, or when <see cref="WithUserInterface"/> is false
        /// (unless <c>TIA_OPENNESS_CONFIRMATION=1</c> enables it for headless).
        /// </summary>
        public bool GetEffectiveConfirmationAutoAcknowledge()
        {
            if (IsEnvironmentFlagSet("TIA_OPENNESS_NO_CONFIRMATION") || !ConfirmationAutoAcknowledge)
            {
                return false;
            }

            return WithUserInterface || IsEnvironmentFlagSet("TIA_OPENNESS_CONFIRMATION");
        }

        private static bool IsEnvironmentFlagSet(string name)
        {
            var value = Environment.GetEnvironmentVariable(name);
            return string.Equals(value, "1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// Effective preferred ConfirmationResult name: <c>TIA_OPENNESS_CONFIRMATION_RESULT</c> overrides
        /// <see cref="ConfirmationPreferredResult"/>.
        /// </summary>
        public string GetEffectiveConfirmationPreferredResult()
        {
            var env = Environment.GetEnvironmentVariable("TIA_OPENNESS_CONFIRMATION_RESULT");
            if (!string.IsNullOrWhiteSpace(env))
            {
                return TiaOpennessConfirmationResultResolver.NormalizeResultName(env);
            }

            return TiaOpennessConfirmationResultResolver.NormalizeResultName(ConfirmationPreferredResult);
        }

        /// <summary>
        /// Merges environment: <c>TIA_OPENNESS_HEADLESS</c>, <c>TIA_OPENNESS_AUTO_DISMISS</c> / <c>TIA_OPENNESS_DISMISS_REMEMBER</c>
        /// (development only: confirm the Openness access dialog), <c>TIA_OPENNESS_NO_CONFIRMATION</c>,
        /// <c>TIA_OPENNESS_CONFIRMATION_RESULT</c>.
        /// </summary>
        public static TiaConnectOptions FromEnvironmentOrDefault()
        {
            var o = new TiaConnectOptions();
            var headless = Environment.GetEnvironmentVariable("TIA_OPENNESS_HEADLESS");
            if (string.Equals(headless, "1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(headless, "true", StringComparison.OrdinalIgnoreCase))
            {
                o.WithUserInterface = false;
            }

            var auto = Environment.GetEnvironmentVariable("TIA_OPENNESS_AUTO_DISMISS");
            var remember = Environment.GetEnvironmentVariable("TIA_OPENNESS_DISMISS_REMEMBER");
            if (string.Equals(remember, "1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(remember, "true", StringComparison.OrdinalIgnoreCase))
            {
                o.OpennessAccessDialog = TiaOpennessAccessDialogAction.AcceptAndRemember;
            }
            else if (string.Equals(auto, "1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(auto, "true", StringComparison.OrdinalIgnoreCase))
            {
                o.OpennessAccessDialog = TiaOpennessAccessDialogAction.AcceptOnce;
            }

            var timeoutSec = Environment.GetEnvironmentVariable("TIA_OPENNESS_DISMISS_TIMEOUT_SEC");
            if (int.TryParse(timeoutSec, out var sec) && sec > 0 && sec < 600)
            {
                o.OpennessAccessDialogTimeout = TimeSpan.FromSeconds(sec);
            }

            var noConfirmation = Environment.GetEnvironmentVariable("TIA_OPENNESS_NO_CONFIRMATION");
            if (string.Equals(noConfirmation, "1", StringComparison.OrdinalIgnoreCase)
                || string.Equals(noConfirmation, "true", StringComparison.OrdinalIgnoreCase))
            {
                o.ConfirmationAutoAcknowledge = false;
            }

            var confirmationResult = Environment.GetEnvironmentVariable("TIA_OPENNESS_CONFIRMATION_RESULT");
            if (!string.IsNullOrWhiteSpace(confirmationResult))
            {
                o.ConfirmationPreferredResult = TiaOpennessConfirmationResultResolver.NormalizeResultName(confirmationResult);
            }

            return o;
        }
    }
}
