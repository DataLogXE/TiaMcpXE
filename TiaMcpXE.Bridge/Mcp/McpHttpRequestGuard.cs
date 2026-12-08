// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Header checks for the local HTTP MCP endpoint. A loopback bind alone does not stop a web page in the user's
    /// browser from posting to <c>http://127.0.0.1:port/mcp</c>: a <c>text/plain</c> POST needs no CORS preflight.
    /// MCP clients send no <c>Origin</c> and <c>Content-Type: application/json</c>; browsers always send
    /// <c>Origin</c> on cross-origin requests, so requests from non-loopback origins, with a foreign <c>Host</c>
    /// (DNS rebinding) or with a non-JSON body type are refused before the JSON-RPC dispatcher sees them.
    /// </summary>
    public static class McpHttpRequestGuard
    {
        public const int ForbiddenStatus = 403;

        public const int UnsupportedMediaTypeStatus = 415;

        /// <summary>Returns null when the request may be handled, otherwise the refusal message.</summary>
        public static string Check(string httpMethod, string origin, string host, string contentType, out int statusCode)
        {
            statusCode = 0;
            if (!string.IsNullOrEmpty(origin) && !IsLoopbackOrigin(origin))
            {
                statusCode = ForbiddenStatus;
                return "Origin '" + origin + "' is not allowed; the MCP endpoint only accepts local clients.";
            }

            if (!IsLoopbackHost(host))
            {
                statusCode = ForbiddenStatus;
                return "Host '" + (host ?? string.Empty) + "' is not allowed; use http://127.0.0.1:<port>/mcp.";
            }

            if (string.Equals(httpMethod, "POST", StringComparison.OrdinalIgnoreCase) && !IsJsonContentType(contentType))
            {
                statusCode = UnsupportedMediaTypeStatus;
                return "Content-Type must be application/json.";
            }

            return null;
        }

        internal static bool IsLoopbackOrigin(string origin)
        {
            if (!Uri.TryCreate(origin.Trim(), UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
            {
                return false;
            }

            return IsLoopbackHostName(uri.Host);
        }

        internal static bool IsLoopbackHost(string host)
        {
            if (string.IsNullOrWhiteSpace(host))
            {
                return false;
            }

            return Uri.TryCreate("http://" + host.Trim() + "/", UriKind.Absolute, out var uri) && IsLoopbackHostName(uri.Host);
        }

        internal static bool IsJsonContentType(string contentType)
        {
            if (string.IsNullOrWhiteSpace(contentType))
            {
                return false;
            }

            var semicolon = contentType.IndexOf(';');
            var mediaType = (semicolon >= 0 ? contentType.Substring(0, semicolon) : contentType).Trim();
            return string.Equals(mediaType, "application/json", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsLoopbackHostName(string hostName)
        {
            return string.Equals(hostName, "127.0.0.1", StringComparison.Ordinal)
                || string.Equals(hostName, "localhost", StringComparison.OrdinalIgnoreCase)
                || string.Equals(hostName, "[::1]", StringComparison.Ordinal);
        }
    }
}
