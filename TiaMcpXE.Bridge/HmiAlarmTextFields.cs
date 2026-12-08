// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Security;
using System.Text;
using System.Text.RegularExpressions;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Parameter output fields in WinCC Unified alarm texts. TIA stores them as markup (read live from a field inserted in
    /// the TIA UI, V21): <c>&lt;body&gt;&lt;p&gt;Level &lt;field ref="0" /&gt;&lt;/p&gt;&lt;/body&gt;&lt;fieldinfos&gt;&lt;fieldinfo name="0"
    /// domaintype="HMIAlarmParameter1WithoutCommonTextList"&gt;&lt;reference TargetID="@OpenLink"&gt;&lt;name&gt;Siemens.Simatic.Hmi.Utah.Alarm.HmiAnalogAlarm:Alarm&lt;/name&gt;
    /// &lt;/reference&gt;&lt;domaindata&gt;&lt;format displaytype="Decimal" length="5" precision="0" alignment="Right" zeropadding="False" /&gt;
    /// &lt;/domaindata&gt;&lt;/fieldinfo&gt;&lt;/fieldinfos&gt;</c>. Agents write and read the placeholder <c>{param1}</c> or
    /// <c>{param1:5.1}</c> (parameter number 1-10, optional length.precision) instead.
    /// </summary>
    internal static class HmiAlarmTextFields
    {
        public const int MaxParameter = 10;

        private static readonly Regex Placeholder = new Regex(
            @"\{param(?<n>\d{1,2})(?::(?<len>\d{1,2})(?:\.(?<prec>\d{1,2}))?)?\}",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex FieldInfos = new Regex(@"<fieldinfos>.*?</fieldinfos>", RegexOptions.Singleline | RegexOptions.IgnoreCase);

        private static readonly Regex FieldInfo = new Regex(
            @"<fieldinfo\s+name=""(?<ref>[^""]*)""\s+domaintype=""HMIAlarmParameter(?<n>\d+)[^""]*""(?<rest>.*?)</fieldinfo>",
            RegexOptions.Singleline | RegexOptions.IgnoreCase);

        private static readonly Regex FormatElement = new Regex(
            @"<format\b[^>]*\blength=""(?<len>\d+)""[^>]*\bprecision=""(?<prec>\d+)""",
            RegexOptions.IgnoreCase);

        private static readonly Regex FieldRef = new Regex(@"<field\s+ref=""(?<ref>[^""]*)""\s*/>", RegexOptions.IgnoreCase);

        /// <summary>Tests: forces the TIA major version the markup is built for (null uses the loaded Openness).</summary>
        internal static int? MajorVersionOverride { get; set; }

        /// <summary>
        /// TIA Portal V19 refuses every alarm text with a parameter field set through Openness ("The argument 'text' ... has an
        /// invalid format"), even the exact markup the V19 UI writes (fields inserted by hand and read back, with
        /// an additional empty subreference element); V20 and V21 accept it.
        /// </summary>
        internal static void ThrowIfFieldsNotWritable()
        {
            var major = MajorVersionOverride ?? TiaOpennessInstallPaths.LoadedInstallation?.MajorVersion;
            if (major.HasValue && major.Value <= 19)
            {
                throw new TiaMcpException(
                    McpErrorCodes.NotSupportedInVersion,
                    "TIA Portal V" + major.Value + " Openness cannot write parameter fields ({param1}) into alarm texts.",
                    "Write the text without placeholders and insert the parameter field in TIA Portal (right-click the alarm text, "
                    + "Insert parameter field), or use a TIA Portal V20 or newer instance.");
            }
        }
        public static bool HasPlaceholders(string text)
        {
            return !string.IsNullOrEmpty(text) && Placeholder.IsMatch(text);
        }

        /// <summary>Parameter numbers (1-based) used by the placeholders in <paramref name="text"/>.</summary>
        public static int[] PlaceholderParameters(string text)
        {
            return string.IsNullOrEmpty(text)
                ? Array.Empty<int>()
                : Placeholder.Matches(text).Cast<Match>().Select(m => int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture)).Distinct().ToArray();
        }

        /// <summary>
        /// Builds the stored markup from plain text with placeholders; <paramref name="alarmTypeName"/> is HmiAnalogAlarm or
        /// HmiDiscreteAlarm. Lines become paragraphs; the default field format is Decimal, length 5, precision 0 as TIA inserts it.
        /// </summary>
        public static string BuildMarkup(string text, string alarmTypeName, string alarmName)
        {
            var body = new StringBuilder("<body>");
            var infos = new StringBuilder();
            var refIndex = 0;
            foreach (var line in (text ?? string.Empty).Replace("\r\n", "\n").Split('\n'))
            {
                body.Append("<p>");
                var last = 0;
                foreach (Match m in Placeholder.Matches(line))
                {
                    var n = int.Parse(m.Groups["n"].Value, CultureInfo.InvariantCulture);
                    if (n < 1 || n > MaxParameter)
                    {
                        throw new ArgumentException("{param" + n + "}: alarm parameters are numbered 1 to " + MaxParameter + ".");
                    }

                    var length = m.Groups["len"].Success ? int.Parse(m.Groups["len"].Value, CultureInfo.InvariantCulture) : 5;
                    var precision = m.Groups["prec"].Success ? int.Parse(m.Groups["prec"].Value, CultureInfo.InvariantCulture) : 0;
                    body.Append(Escape(line.Substring(last, m.Index - last)));
                    var name = refIndex.ToString(CultureInfo.InvariantCulture);
                    body.Append("<field ref=\"").Append(name).Append("\" />");
                    infos.Append("<fieldinfo name=\"").Append(name).Append("\" domaintype=\"HMIAlarmParameter")
                        .Append(n.ToString(CultureInfo.InvariantCulture)).Append("WithoutCommonTextList\">")
                        .Append("<reference TargetID=\"@OpenLink\"><name>Siemens.Simatic.Hmi.Utah.Alarm.")
                        .Append(Escape(alarmTypeName)).Append(':').Append(Escape(alarmName)).Append("</name></reference>")
                        .Append("<domaindata><format displaytype=\"Decimal\" length=\"").Append(length.ToString(CultureInfo.InvariantCulture))
                        .Append("\" precision=\"").Append(precision.ToString(CultureInfo.InvariantCulture))
                        .Append("\" alignment=\"Right\" zeropadding=\"False\" /></domaindata></fieldinfo>");
                    refIndex++;
                    last = m.Index + m.Length;
                }

                body.Append(Escape(line.Substring(last))).Append("</p>");
            }

            body.Append("</body>");
            if (infos.Length > 0)
            {
                body.Append("<fieldinfos>").Append(infos).Append("</fieldinfos>");
            }

            return body.ToString();
        }

        /// <summary>Replaces parameter fields in stored markup by {paramN} / {paramN:len.prec} and drops the field definitions.</summary>
        public static string ToPlaceholders(string formatted)
        {
            if (string.IsNullOrEmpty(formatted) || formatted.IndexOf("<field", StringComparison.OrdinalIgnoreCase) < 0)
            {
                return formatted;
            }

            var byRef = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (Match info in FieldInfo.Matches(formatted))
            {
                var placeholder = "{param" + info.Groups["n"].Value;
                var format = FormatElement.Match(info.Groups["rest"].Value);
                if (format.Success && (format.Groups["len"].Value != "5" || format.Groups["prec"].Value != "0"))
                {
                    placeholder += ":" + format.Groups["len"].Value + "." + format.Groups["prec"].Value;
                }

                byRef[info.Groups["ref"].Value] = placeholder + "}";
            }

            var withoutInfos = FieldInfos.Replace(formatted, string.Empty);
            return FieldRef.Replace(withoutInfos, m => byRef.TryGetValue(m.Groups["ref"].Value, out var p) ? p : "{field}");
        }

        private static string Escape(string value)
        {
            return SecurityElement.Escape(value ?? string.Empty) ?? string.Empty;
        }
    }
}
