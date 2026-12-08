// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Linq;
using System.Security;
using System.Text;

namespace TiaMcpXE.Bridge
{
    /// <summary>
    /// Writes the import XML of one project graphic (MultiLingualGraphicComposition.Import) for an image file, in the shape
    /// MultiLingualGraphic.Export writes in V21: a Hmi.Globalization.MultiLingualGraphic with Name and the default image as
    /// DefaultImageStream external="path", a relative path into the "&lt;xml name&gt; files" folder next to the XML.
    /// </summary>
    internal static class ProjectGraphicXml
    {
        internal static readonly string[] ImageExtensions = { ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".ico", ".svg", ".emf", ".wmf", ".tif", ".tiff" };

        internal static bool IsSupportedImage(string extension)
        {
            return ImageExtensions.Contains((extension ?? string.Empty).ToLowerInvariant());
        }

        /// <summary>Copies <paramref name="image"/> next to a new XML in <paramref name="directory"/> and returns the XML file.</summary>
        internal static FileInfo Write(string directory, string graphicName, FileInfo image)
        {
            const string baseName = "graphic";
            var filesFolder = Directory.CreateDirectory(Path.Combine(directory, baseName + " files"));
            var imageName = "DefaultImageStream" + image.Extension.ToLowerInvariant();
            image.CopyTo(Path.Combine(filesFolder.FullName, imageName), true);
            var xml = new FileInfo(Path.Combine(directory, baseName + ".xml"));
            File.WriteAllText(xml.FullName, BuildXml(graphicName, baseName + " files\\" + imageName), new UTF8Encoding(true));
            return xml;
        }

        internal static string BuildXml(string graphicName, string relativeImagePath)
        {
            return "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n"
                + "<Document>\r\n"
                + "  <Engineering version=\"V21\" />\r\n"
                + "  <Hmi.Globalization.MultiLingualGraphic ID=\"0\">\r\n"
                + "    <AttributeList>\r\n"
                + "      <DefaultDithering>false</DefaultDithering>\r\n"
                + "      <DefaultImageStream external=\"path\">" + SecurityElement.Escape(relativeImagePath) + "</DefaultImageStream>\r\n"
                + "      <DefaultSmoothness>false</DefaultSmoothness>\r\n"
                + "      <Name>" + SecurityElement.Escape(graphicName) + "</Name>\r\n"
                + "    </AttributeList>\r\n"
                + "  </Hmi.Globalization.MultiLingualGraphic>\r\n"
                + "</Document>\r\n";
        }
    }
}
