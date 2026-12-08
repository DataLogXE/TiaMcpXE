// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Linq;
using System.Reflection;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Reads writability from an Openness <c>EngineeringAttributeInfo</c> (result of <c>GetAttributeInfos</c>), whose
    /// V21 members are <c>Name</c>, <c>AccessMode</c> (<c>EngineeringAttributeAccessMode</c>: None, Read, Write,
    /// ReadWrite), <c>CreateRelevance</c> and <c>SupportedTypes</c>; there is no <c>Writable</c> property.
    /// </summary>
    internal static class EngineeringAttributeAccess
    {
        private const long WriteFlag = 2;

        /// <summary>True/false from <c>AccessMode</c> (or a <c>Writable</c> bool on other info types); null when unknown.</summary>
        internal static bool? IsWritable(object attributeInfo)
        {
            if (attributeInfo == null)
            {
                return null;
            }

            var type = attributeInfo.GetType();
            if (type.GetProperty("Writable", BindingFlags.Instance | BindingFlags.Public)?.GetValue(attributeInfo, null) is bool writable)
            {
                return writable;
            }

            return IsWritableAccessMode(type.GetProperty("AccessMode", BindingFlags.Instance | BindingFlags.Public)?.GetValue(attributeInfo, null));
        }

        /// <summary>The value types listed in <c>EngineeringAttributeInfo.SupportedTypes</c>; empty when unknown.</summary>
        internal static Type[] SupportedTypes(object attributeInfo)
        {
            var value = attributeInfo?.GetType().GetProperty("SupportedTypes", BindingFlags.Instance | BindingFlags.Public)?.GetValue(attributeInfo, null);
            return value is System.Collections.IEnumerable types
                ? types.OfType<Type>().ToArray()
                : Type.EmptyTypes;
        }

        /// <summary>Interprets an <c>EngineeringAttributeAccessMode</c> value (enum, number or name); null when unknown.</summary>
        internal static bool? IsWritableAccessMode(object accessMode)
        {
            switch (accessMode)
            {
                case null:
                    return null;
                case Enum e:
                    return (Convert.ToInt64(e) & WriteFlag) != 0;
                case int i:
                    return (i & WriteFlag) != 0;
                case long l:
                    return (l & WriteFlag) != 0;
                case string s:
                    return s.IndexOf("Write", StringComparison.OrdinalIgnoreCase) >= 0;
                default:
                    return null;
            }
        }
    }
}
