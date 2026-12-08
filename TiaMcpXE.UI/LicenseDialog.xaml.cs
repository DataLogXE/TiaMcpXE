// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace TiaMcpXE.UI;

/// <summary>Shows the TiaMcpXE license and the third-party notices (embedded from LICENSE and THIRD-PARTY-NOTICES.txt).</summary>
public partial class LicenseDialog : Window
{
    public LicenseDialog()
    {
        InitializeComponent();
        SourceInitialized += (s, e) => MainWindow.ApplyCaptionColors(new WindowInteropHelper(this).Handle);
        ProductText.Text = "TiaMcpXE " + AppAssemblyInfo.DisplayVersionLabel;
        LicenseTextBox.Text = ReadResource("TiaMcpXE.LICENSE.txt")
            + "\r\n\r\n----------------------------------------------------------------------\r\n\r\n"
            + ReadResource("TiaMcpXE.THIRD-PARTY-NOTICES.txt");
    }

    private static string ReadResource(string name)
    {
        using (var stream = typeof(LicenseDialog).Assembly.GetManifestResourceStream(name))
        {
            if (stream == null)
            {
                return "(" + name + " is missing from this build.)";
            }

            using (var reader = new StreamReader(stream, Encoding.UTF8))
            {
                return reader.ReadToEnd().Replace("\r\n", "\n").Replace("\n", "\r\n");
            }
        }
    }
}
