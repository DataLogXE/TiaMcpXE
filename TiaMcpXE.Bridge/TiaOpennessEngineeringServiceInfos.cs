// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Siemens Openness <c>IEngineeringServiceProvider.GetServiceInfos</c> plus <c>GetService</c> using the
    /// catalog <see cref="Type"/> instance (same identity Openness registers services under). See Safety resolution pattern.
    /// </summary>
    internal static class TiaOpennessEngineeringServiceInfos
    {
        private const string IEngineeringServiceProviderTypeName = "Siemens.Engineering.IEngineeringServiceProvider";

        /// <summary>
        /// Invokes <c>GetServiceInfos</c> on the explicit <c>IEngineeringServiceProvider</c> interface when needed.
        /// </summary>
        public static IList TryGetServiceInfosList(object serviceProvider)
        {
            if (serviceProvider == null)
            {
                return null;
            }

            try
            {
                var ifaceType = serviceProvider.GetType().GetInterface(IEngineeringServiceProviderTypeName, false);
                if (ifaceType == null)
                {
                    return null;
                }

                var m = ifaceType.GetMethod(
                    "GetServiceInfos",
                    BindingFlags.Public | BindingFlags.Instance,
                    null,
                    Type.EmptyTypes,
                    null);
                if (m == null)
                {
                    return null;
                }

                return m.Invoke(serviceProvider, null) as IList;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// For each <c>EngineeringServiceInfo</c> whose <c>Type</c> matches <paramref name="match"/>,
        /// calls <see cref="TiaOpennessDeviceOperations.InvokeGetServiceAny"/>; returns first non-null service.
        /// </summary>
        public static object TryGetServiceByRegisteredType(object serviceProvider, Func<Type, bool> match)
        {
            if (serviceProvider == null || match == null)
            {
                return null;
            }

            var infos = TryGetServiceInfosList(serviceProvider);
            if (infos == null || infos.Count == 0)
            {
                return null;
            }

            for (var i = 0; i < infos.Count; i++)
            {
                object item = null;
                try
                {
                    item = infos[i];
                }
                catch
                {
                    continue;
                }

                if (item == null)
                {
                    continue;
                }

                Type catalogType = null;
                try
                {
                    var p = item.GetType().GetProperty("Type", BindingFlags.Instance | BindingFlags.Public);
                    catalogType = p?.GetValue(item, null) as Type;
                }
                catch
                {
                    continue;
                }

                if (catalogType == null || !match(catalogType))
                {
                    continue;
                }

                var svc = TiaOpennessDeviceOperations.InvokeGetServiceAny(serviceProvider, catalogType);
                if (svc != null)
                {
                    return svc;
                }
            }

            return null;
        }

        /// <summary>
        /// First <paramref name="max"/> registered service type full names for diagnostics (e.g. MCP errors).
        /// </summary>
        public static string FormatRegisteredServiceTypes(object serviceProvider, int max)
        {
            if (max <= 0)
            {
                return string.Empty;
            }

            var infos = TryGetServiceInfosList(serviceProvider);
            if (infos == null || infos.Count == 0)
            {
                return "(GetServiceInfos empty or unavailable)";
            }

            var parts = new List<string>(Math.Min(infos.Count, max));
            for (var i = 0; i < infos.Count && parts.Count < max; i++)
            {
                object item = null;
                try
                {
                    item = infos[i];
                }
                catch
                {
                    continue;
                }

                if (item == null)
                {
                    continue;
                }

                try
                {
                    var p = item.GetType().GetProperty("Type", BindingFlags.Instance | BindingFlags.Public);
                    if (p?.GetValue(item, null) is Type ct && !string.IsNullOrEmpty(ct.FullName))
                    {
                        parts.Add(ct.FullName);
                    }
                }
                catch
                {
                    // ignore
                }
            }

            return parts.Count == 0 ? "(no Type property on infos)" : string.Join("; ", parts);
        }

        /// <summary>
        /// True when <paramref name="t"/> names an Openness address controller service type.
        /// </summary>
        public static bool IsAddressControllerServiceType(Type t)
        {
            if (t == null)
            {
                return false;
            }

            if (!string.Equals(t.Name, "AddressController", StringComparison.Ordinal))
            {
                return false;
            }

            return (t.Namespace ?? string.Empty).IndexOf("Siemens.Engineering", StringComparison.Ordinal) >= 0;
        }
    }
}
