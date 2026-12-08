// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Security;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>Pure XML format helpers for WinCC Unified HMI round-trip (testable without TIA).</summary>
    public static class HmiUnifiedXmlFormat
    {
        public const int CurrentSchemaVersion = 1;

        public const string TagTableRootName = "HmiTagTable";
        public const string ScreenRootName = "HmiScreen";
        public const string SchemaVersionAttribute = "schemaVersion";

        public static void ValidateSchemaVersion(XElement root)
        {
            if (root == null)
            {
                throw new ArgumentNullException(nameof(root));
            }

            var versionAttr = root.Attribute(SchemaVersionAttribute);
            if (versionAttr == null)
            {
                throw new InvalidOperationException(
                    "Missing schemaVersion attribute on root element '" + root.Name.LocalName + "'.");
            }

            if (!int.TryParse(versionAttr.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var version)
                || version < 1)
            {
                throw new InvalidOperationException("Invalid schemaVersion: " + versionAttr.Value);
            }

            if (version > CurrentSchemaVersion)
            {
                throw new InvalidOperationException(
                    "Unsupported schemaVersion " + version + " (max supported: " + CurrentSchemaVersion + ").");
            }
        }

        public static XElement CreateDocumentRoot(string rootName)
        {
            return new XElement(
                rootName,
                new XAttribute(SchemaVersionAttribute, CurrentSchemaVersion.ToString(CultureInfo.InvariantCulture)));
        }

        public static string EscapeXmlText(string value)
        {
            return SecurityElement.Escape(value) ?? string.Empty;
        }

        public static string GetElementText(XElement element)
        {
            if (element == null)
            {
                return string.Empty;
            }

            var text = element.Value ?? string.Empty;
            if (text.IndexOf('&') >= 0)
            {
                text = UnescapeLegacyXmlText(text);
            }

            return text;
        }

        public static void SetScalarElement(XElement parent, string name, object value)
        {
            if (parent == null || string.IsNullOrEmpty(name))
            {
                return;
            }

            // XElement encodes text once; do not pre-escape (avoids &amp;lt; double encoding on round-trip).
            parent.Add(new XElement(name, Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty));
        }

        /// <summary>Child element name of one entry of a string list (e.g. the Tags of a script trigger).</summary>
        public const string StringListItemElement = "String";

        /// <summary>True for a list of strings such as Trigger.Tags (List&lt;string&gt;); a plain string is not one.</summary>
        public static bool IsStringList(object value)
        {
            return value is IEnumerable<string> && !(value is string);
        }

        /// <summary>
        /// String list from a JSON array of strings (["A","B"]) or a comma-separated text (A, B); an empty text is an
        /// empty list. Names that contain a comma need the JSON form.
        /// </summary>
        public static List<string> ParseStringList(string value)
        {
            var text = (value ?? string.Empty).Trim();
            if (text.Length == 0)
            {
                return new List<string>();
            }

            if (!text.StartsWith("[", StringComparison.Ordinal))
            {
                return text.Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToList();
            }

            const string expected = "A list value must be a JSON array of strings, e.g. [\"TagA\",\"TagB\"]: ";
            try
            {
                using (var document = JsonDocument.Parse(text))
                {
                    var list = new List<string>();
                    foreach (var element in document.RootElement.EnumerateArray())
                    {
                        if (element.ValueKind != JsonValueKind.String)
                        {
                            throw new ArgumentException(expected + text);
                        }

                        list.Add(element.GetString());
                    }

                    return list;
                }
            }
            catch (JsonException ex)
            {
                throw new ArgumentException(expected + ex.Message);
            }
        }

        /// <summary>Writes a string list as one <see cref="StringListItemElement"/> child per entry.</summary>
        public static void SetStringListElement(XElement parent, string name, IEnumerable<string> values)
        {
            if (parent == null || string.IsNullOrEmpty(name))
            {
                return;
            }

            parent.Add(new XElement(name, (values ?? Enumerable.Empty<string>()).Select(v => new XElement(StringListItemElement, v ?? string.Empty))));
        }

        /// <summary>Entries of an element written by <see cref="SetStringListElement"/>; an empty element is an empty list.</summary>
        public static List<string> ReadStringListElement(XElement element)
        {
            return element == null
                ? new List<string>()
                : element.Elements(StringListItemElement).Select(GetElementText).ToList();
        }

        /// <summary>
        /// True for the text that exports before the list format wrote instead of a list: the .NET type name
        /// (System.Collections.Generic.List`1[System.String]). It carries no entries and must not be imported.
        /// </summary>
        public static bool IsLegacyListTypeNameText(string text)
        {
            return (text ?? string.Empty).Trim().StartsWith("System.Collections.Generic.", StringComparison.Ordinal);
        }

        private static string UnescapeLegacyXmlText(string text)
        {
            for (var i = 0; i < 3; i++)
            {
                var decoded = WebUtility.HtmlDecode(text);
                if (string.Equals(decoded, text, StringComparison.Ordinal))
                {
                    break;
                }

                text = decoded;
            }

            return text;
        }

        /// <summary>Parse Openness Color.ToString form, e.g. Color [A=255, R=128, G=128, B=128].</summary>
        public static bool TryParseOpennessColorString(string value, out byte a, out byte r, out byte g, out byte b)
        {
            a = r = g = b = 0;
            if (string.IsNullOrWhiteSpace(value))
            {
                return false;
            }

            var match = Regex.Match(
                value.Trim(),
                @"Color\s*\[\s*A\s*=\s*(\d+)\s*,\s*R\s*=\s*(\d+)\s*,\s*G\s*=\s*(\d+)\s*,\s*B\s*=\s*(\d+)\s*\]",
                RegexOptions.IgnoreCase,
                TimeSpan.FromSeconds(1));
            if (!match.Success)
            {
                return false;
            }

            a = byte.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            r = byte.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture);
            g = byte.Parse(match.Groups[3].Value, CultureInfo.InvariantCulture);
            b = byte.Parse(match.Groups[4].Value, CultureInfo.InvariantCulture);
            return true;
        }

        /// <summary>Normalize a color value or string to 0xAARRGGBB hex for XML export.</summary>
        public static string NormalizeColorToHex(object value)
        {
            if (value == null)
            {
                return string.Empty;
            }

            if (string.Equals(value.GetType().Name, "Color", StringComparison.Ordinal))
            {
                return ColorToHex(value);
            }

            var text = Convert.ToString(value, CultureInfo.InvariantCulture) ?? string.Empty;
            if (string.IsNullOrWhiteSpace(text))
            {
                return string.Empty;
            }

            if (TryParseOpennessColorString(text, out var a, out var r, out var g, out var b))
            {
                return "0x"
                    + a.ToString("X2", CultureInfo.InvariantCulture)
                    + r.ToString("X2", CultureInfo.InvariantCulture)
                    + g.ToString("X2", CultureInfo.InvariantCulture)
                    + b.ToString("X2", CultureInfo.InvariantCulture);
            }

            var trimmed = text.Trim();
            if (trimmed.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && trimmed.Length == 10)
            {
                return trimmed;
            }

            return text;
        }

        public static string ColorToHex(object color)
        {
            if (color == null)
            {
                return string.Empty;
            }

            var t = color.GetType();
            if (!string.Equals(t.Name, "Color", StringComparison.Ordinal))
            {
                return Convert.ToString(color, CultureInfo.InvariantCulture) ?? string.Empty;
            }

            byte a = ReadColorComponent(color, "A");
            byte r = ReadColorComponent(color, "R");
            byte g = ReadColorComponent(color, "G");
            byte b = ReadColorComponent(color, "B");
            return "0x"
                + a.ToString("X2", CultureInfo.InvariantCulture)
                + r.ToString("X2", CultureInfo.InvariantCulture)
                + g.ToString("X2", CultureInfo.InvariantCulture)
                + b.ToString("X2", CultureInfo.InvariantCulture);
        }

        public static object ParseColorHex(string hex, Type colorType)
        {
            if (string.IsNullOrWhiteSpace(hex) || colorType == null)
            {
                return null;
            }

            var s = hex.Trim();
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(2);
            }

            if (s.Length != 8)
            {
                throw new FormatException("Color hex must be 8 digits (AARRGGBB): " + hex);
            }

            byte a = byte.Parse(s.Substring(0, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            byte r = byte.Parse(s.Substring(2, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            byte g = byte.Parse(s.Substring(4, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            byte b = byte.Parse(s.Substring(6, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);

            if (colorType == typeof(System.Drawing.Color)
                || string.Equals(colorType.FullName, "System.Drawing.Color", StringComparison.Ordinal))
            {
                return System.Drawing.Color.FromArgb(a, r, g, b);
            }

            foreach (var ctor in colorType.GetConstructors())
            {
                var ps = ctor.GetParameters();
                if (ps.Length == 4
                    && ps[0].ParameterType == typeof(byte)
                    && ps[1].ParameterType == typeof(byte)
                    && ps[2].ParameterType == typeof(byte)
                    && ps[3].ParameterType == typeof(byte))
                {
                    return ctor.Invoke(new object[] { a, r, g, b });
                }
            }

            throw new InvalidOperationException("No Color(byte,byte,byte,byte) constructor on " + colorType.FullName);
        }

        private static byte ReadColorComponent(object color, string propertyName)
        {
            var prop = color.GetType().GetProperty(propertyName);
            if (prop == null)
            {
                return 0;
            }

            var v = prop.GetValue(color, null);
            return v is byte b ? b : Convert.ToByte(v, CultureInfo.InvariantCulture);
        }
    }
}
