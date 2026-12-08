// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Reflection;

namespace TiaMcpXE.UI;

/// <summary>
/// Reads display version from generated assembly metadata (csproj Version / AssemblyVersion).
/// </summary>
internal static class AppAssemblyInfo
{
    public static string DisplayVersionLabel => "V" + DisplayVersion;

    public static string DisplayVersion
    {
        get
        {
            var assembly = typeof(AppAssemblyInfo).Assembly;
            var informational = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>();
            if (informational != null && !string.IsNullOrWhiteSpace(informational.InformationalVersion))
            {
                return TrimBuildMetadata(informational.InformationalVersion);
            }

            var version = assembly.GetName().Version;
            if (version == null)
            {
                return "0.0.0";
            }

            return version.Revision >= 0
                ? $"{version.Major}.{version.Minor}.{version.Build}"
                : $"{version.Major}.{version.Minor}";
        }
    }

    private static string TrimBuildMetadata(string value)
    {
        var plus = value.IndexOf('+');
        return plus >= 0 ? value.Substring(0, plus) : value;
    }
}
