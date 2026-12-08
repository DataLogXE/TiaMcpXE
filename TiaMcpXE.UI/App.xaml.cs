// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Threading;
using System.Windows;

namespace TiaMcpXE.UI;

/// <summary>
/// Interaction logic for App.xaml. Enforces a single running UI process via a named mutex.
/// </summary>
public partial class App : Application
{
    private const string SingleInstanceMutexName = @"Local\TiaMcpXE_SingleUserInterface";

    private Mutex _singleInstanceMutex;

    /// <summary>HTTP MCP port from <c>--http-port</c>; null keeps the default.</summary>
    public static int? HttpPortOverride { get; private set; }

    /// <summary>TCP bridge port from <c>--tcp-port</c>; null keeps the default.</summary>
    public static int? TcpPortOverride { get; private set; }

    protected override void OnStartup(StartupEventArgs e)
    {
        // A second UI on its own ports (e.g. a development build next to the installed one) gets its own single-instance
        // mutex, so one UI per port pair may run.
        HttpPortOverride = ParsePortArgument(e.Args, "--http-port");
        TcpPortOverride = ParsePortArgument(e.Args, "--tcp-port");
        var mutexName = HttpPortOverride == null && TcpPortOverride == null
            ? SingleInstanceMutexName
            : SingleInstanceMutexName + "_" + (HttpPortOverride ?? TiaMcpXE.Bridge.TiaMcpDefaults.HttpMcpPort)
                + "_" + (TcpPortOverride ?? TiaMcpXE.Bridge.TiaMcpDefaults.TcpBridgePort);
        try
        {
            _singleInstanceMutex = new Mutex(true, mutexName, out _);
        }
        catch (UnauthorizedAccessException)
        {
            _singleInstanceMutex = new Mutex(false, mutexName, out _);
        }

        if (!WaitMutexOrAbandoned(_singleInstanceMutex))
        {
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            MessageBox.Show(
                "TiaMcpXE is already running on these ports. Only one instance per port pair is allowed.",
                "TiaMcpXE",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            Shutdown(0);
            return;
        }

        base.OnStartup(e);
        // Closing the main window ends the app even if a dialog or other window is still open.
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        UiThemes.Apply(UiThemes.LoadSaved(), save: false);
        var mainWindow = new MainWindow();
        MainWindow = mainWindow;
        mainWindow.Show();
    }

    /// <summary>Port after <paramref name="name"/> (<c>--http-port 47134</c> or <c>--http-port=47134</c>); null when absent.</summary>
    internal static int? ParsePortArgument(string[] args, string name)
    {
        for (var i = 0; i < (args?.Length ?? 0); i++)
        {
            string text = null;
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
            {
                text = args[i + 1];
            }
            else if (args[i].StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))
            {
                text = args[i].Substring(name.Length + 1);
            }

            if (text != null)
            {
                return int.TryParse(text, out var port) && port > 0 && port <= 65535
                    ? port
                    : throw new ArgumentException(name + " needs a port between 1 and 65535, got '" + text + "'.");
            }
        }

        return null;
    }

    private static bool WaitMutexOrAbandoned(Mutex m)
    {
        if (m == null)
        {
            return false;
        }

        try
        {
            return m.WaitOne(0, false);
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_singleInstanceMutex != null)
        {
            try
            {
                _singleInstanceMutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Not owned in this context.
            }
            catch (ObjectDisposedException)
            {
                // ignored
            }
            finally
            {
                try
                {
                    _singleInstanceMutex.Dispose();
                }
                catch
                {
                    // ignored
                }

                _singleInstanceMutex = null;
            }
        }

        base.OnExit(e);
    }
}
