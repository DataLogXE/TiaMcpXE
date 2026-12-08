// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Windows;
using Velopack;

namespace TiaMcpXE.UI;

/// <summary>
/// WPF entry point with Velopack install/uninstall hooks. Updates are installed only on request from the update
/// dialog (<see cref="UpdateDialog"/>), never automatically.
/// </summary>
public static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        VelopackApp.Build()
            .SetAutoApplyOnStartup(false)
            .Run();

        var app = new App();
        app.InitializeComponent();
        var exitCode = app.Run();

        // End the process explicitly: Openness or an abandoned shutdown step (see MainWindow.OnClosed) can leave
        // foreground threads behind, which would keep the process alive after the window has closed.
        Environment.Exit(exitCode);
    }
}
