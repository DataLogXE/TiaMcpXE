// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

namespace TiaMcpXE.Bridge
{
    /// <summary>How to respond to the Siemens "Openness access" security dialog (UI button choice).</summary>
    public enum TiaOpennessAccessDialogAction
    {
        /// <summary>Do not auto-click; user must confirm manually.</summary>
        None = 0,

        /// <summary>Click "Ja" / "Yes" (one-time allow).</summary>
        AcceptOnce = 1,

        /// <summary>Click "Ja, alle" / "Yes, to all" (remember; may require elevation — see handler logs).</summary>
        AcceptAndRemember = 2
    }
}
