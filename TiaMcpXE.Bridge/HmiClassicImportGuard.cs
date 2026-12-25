// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Xml.Linq;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Checks classic HMI import files for content that ends the TIA Portal process instead of failing the import.
    /// Live (TIA V21 Update 3, TP700 Comfort): importing an Hmi.Screen.Circle whose Height differs from its
    /// Width reported "The dependent property Height ... has an invalid value" and then the TIA Portal process ended.
    /// </summary>
    internal static class HmiClassicImportGuard
    {
        /// <summary>One problem per offending element; empty when the file may be imported.</summary>
        internal static IReadOnlyList<string> FindCrashingContent(string xml)
        {
            var problems = new List<string>();
            XDocument document;
            try
            {
                document = XDocument.Parse(xml);
            }
            catch (System.Xml.XmlException ex)
            {
                // Malformed files are rejected by Openness itself with a line number; nothing here can crash TIA.
                return new[] { "The file is no well-formed XML: " + ex.Message };
            }

            foreach (var circle in document.Descendants().Where(e => e.Name.LocalName == "Hmi.Screen.Circle"))
            {
                var attributes = circle.Element("AttributeList");
                var width = attributes?.Element("Width")?.Value?.Trim();
                var height = attributes?.Element("Height")?.Value?.Trim();
                if (!string.IsNullOrEmpty(width) && !string.IsNullOrEmpty(height) && !string.Equals(width, height, StringComparison.Ordinal))
                {
                    var name = attributes.Element("ObjectName")?.Value ?? "(unnamed)";
                    problems.Add("Circle '" + name + "' has Width " + width + " and Height " + height
                        + "; a circle needs Height equal to Width (importing it ended the TIA Portal V21 process).");
                }
            }

            foreach (var connection in document.Descendants().Where(e => e.Name.LocalName == "Hmi.Communication.Connection"))
            {
                var attributes = connection.Element("AttributeList");
                if (string.IsNullOrWhiteSpace(attributes?.Element("Driver")?.Value))
                {
                    problems.Add("Connection '" + (attributes?.Element("Name")?.Value ?? "(unnamed)")
                        + "' has no Driver (e.g. SIMATIC S7 1500); importing it ended the TIA Portal V21 process.");
                }
            }

            return problems;
        }
    }
}
