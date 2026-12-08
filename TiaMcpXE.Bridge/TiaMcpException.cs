// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Bridge failure with a stable machine-readable <see cref="Code"/> (see <see cref="McpErrorCodes"/>) and an
    /// actionable <see cref="Hint"/> for the MCP client (next tool call in <c>ToolName(operation)</c> notation).
    /// </summary>
    public class TiaMcpException : InvalidOperationException
    {
        public TiaMcpException(string code, string message, string hint = null, Exception innerException = null, object details = null)
            : base(message, innerException)
        {
            Code = string.IsNullOrWhiteSpace(code) ? McpErrorCodes.InternalError : code;
            Hint = hint;
            Details = details;
        }

        public string Code { get; }

        public string Hint { get; }

        /// <summary>Optional JSON-serializable payload (e.g. candidate list for an ambiguous key).</summary>
        public object Details { get; }
    }
}
