// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Reflection;
using System.Runtime.InteropServices;

namespace TiaMcpXE.Bridge
{
    /// <summary>Unwraps reflection wrappers around Openness exceptions and detects a lost TIA Portal session.</summary>
    public static class TiaOpennessExceptionClassifier
    {
        private const int RpcEDisconnected = unchecked((int)0x80010108);
        private const int RpcSServerUnavailable = unchecked((int)0x800706BA);
        private const int RpcSCallFailed = unchecked((int)0x800706BE);

        /// <summary>Returns the innermost meaningful exception of reflection / task wrappers.</summary>
        public static Exception Unwrap(Exception ex)
        {
            var current = ex;
            while (current != null)
            {
                if (current is TargetInvocationException && current.InnerException != null)
                {
                    current = current.InnerException;
                    continue;
                }

                if (current is AggregateException aggregate && aggregate.InnerExceptions.Count == 1)
                {
                    current = aggregate.InnerExceptions[0];
                    continue;
                }

                break;
            }

            return current;
        }

        /// <summary>
        /// True when the exception means the attached TIA Portal process or its Openness session is gone.
        /// <c>EngineeringObjectDisposedException</c> is not a session loss: the V21 manual lists it among the recoverable
        /// exceptions, thrown when accessing objects which no longer exist (see <see cref="IsObjectDisposed"/>).
        /// </summary>
        public static bool IsSessionLoss(Exception ex)
        {
            for (var current = ex; current != null; current = current.InnerException)
            {
                var typeName = current.GetType().Name;
                if (typeName == "NonRecoverableException"
                    || current is InvalidComObjectException
                    || IsPortalDisposed(current))
                {
                    return true;
                }

                if (current is COMException com
                    && (com.HResult == RpcEDisconnected || com.HResult == RpcSServerUnavailable || com.HResult == RpcSCallFailed))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// True when the chain contains an <c>EngineeringObjectDisposedException</c>: a recoverable access to an Openness
        /// object that no longer exists (deleted or replaced earlier, or a stale cached reference).
        /// </summary>
        public static bool IsObjectDisposed(Exception ex)
        {
            for (var current = ex; current != null; current = current.InnerException)
            {
                if (current.GetType().Name == "EngineeringObjectDisposedException")
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>
        /// The object is gone because TIA Portal itself ended, not because it was deleted in a project: either the disposed
        /// object is the TiaPortal, or TIA says so in the text of any other object (a call that was running). Windows may
        /// still list the process at that moment.
        /// </summary>
        private static bool IsPortalDisposed(Exception ex)
        {
            if (ex.GetType().Name != "EngineeringObjectDisposedException")
            {
                return false;
            }

            var message = ex.Message ?? string.Empty;
            return message.IndexOf("'Siemens.Engineering.TiaPortal'", StringComparison.Ordinal) >= 0
                || message.IndexOf("killed or is no longer running", StringComparison.OrdinalIgnoreCase) >= 0
                || message.IndexOf("disposed or stopped running", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>True for exception types declared by the Siemens.Engineering assemblies.</summary>
        public static bool IsOpennessException(Exception ex)
        {
            var ns = ex?.GetType().Namespace;
            return ns != null && ns.StartsWith("Siemens.Engineering", StringComparison.Ordinal);
        }
    }
}
