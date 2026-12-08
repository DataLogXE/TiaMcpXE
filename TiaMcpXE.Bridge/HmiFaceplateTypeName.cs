// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.Text.RegularExpressions;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// The containedType of a faceplate container, which Create&lt;HmiFaceplateContainer&gt;(name, containedTypeValue) takes
    /// as <c>V&lt;version&gt;\&lt;type name&gt;</c> (e.g. V0.0.1\FP_Basic, as ContainedType of an existing instance reads).
    /// The spellings models take from other places are mapped to it: "FP_Basic V0.0.1" (the old help
    /// text), "FP_Basic V 0.0.1" (Classic export) and "FP_Basic_V_0_0_1" (runtime name).
    /// </summary>
    internal static class HmiFaceplateTypeName
    {
        internal const string FormHint =
            "containedType of a faceplate has the form V<version>\\<type name>, e.g. V0.0.1\\FP_Basic (the type and its "
            + "versions: TiaProjectLibrary(typesList); ContainedType of an existing instance: TiaHmiUnified(itemGet, screen)).";

        private static readonly Regex Canonical = new Regex(@"^V\d+(\.\d+)*\\.+$", RegexOptions.CultureInvariant);

        private static readonly Regex NameSpaceVersion = new Regex(
            @"^(?<name>.+?)\s+V\s*(?<version>\d+(\.\d+)+)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        private static readonly Regex RuntimeName = new Regex(
            @"^(?<name>.+?)_V_(?<version>\d+(_\d+)+)$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        /// <summary>The canonical form; input that is canonical already or matches no known spelling is returned trimmed.</summary>
        internal static string Normalize(string containedType)
        {
            var value = (containedType ?? string.Empty).Trim();
            if (value.Length == 0 || Canonical.IsMatch(value))
            {
                return value;
            }

            var match = NameSpaceVersion.Match(value);
            if (match.Success)
            {
                return "V" + match.Groups["version"].Value + "\\" + match.Groups["name"].Value.Trim();
            }

            match = RuntimeName.Match(value);
            if (match.Success)
            {
                return "V" + match.Groups["version"].Value.Replace('_', '.') + "\\" + match.Groups["name"].Value;
            }

            return value;
        }
    }
}
