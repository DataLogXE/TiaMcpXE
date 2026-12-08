// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Shared <c>GetService&amp;lt;T&amp;gt;</c> invocation for TIA Openness project/device objects (reflection).
    /// </summary>
    internal static class TiaOpennessEngineeringGetService
    {
        public static object Invoke(object target, Type serviceType)
        {
            if (target == null)
            {
                throw new ArgumentNullException(nameof(target));
            }

            if (serviceType == null)
            {
                throw new ArgumentNullException(nameof(serviceType));
            }

            var resolved = TiaOpennessDeviceOperations.InvokeGetServiceAny(target, serviceType);
            if (resolved == null)
            {
                throw new InvalidOperationException(
                    "GetService returned null for "
                    + target.GetType().FullName
                    + " with service type "
                    + serviceType.FullName
                    + ".");
            }

            return resolved;
        }
    }
}
