// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using TiaMcpXE.UI.Interop;

namespace TiaMcpXE.UI;

public partial class McpConfigDialog : Window
{
    public McpConfigDialog(string cursorJson, string claudeCodeCommand)
    {
        InitializeComponent();
        SourceInitialized += (s, e) => MainWindow.ApplyCaptionColors(new WindowInteropHelper(this).Handle);
        ConfigTextBox.Text = cursorJson;
        ClaudeCommandTextBox.Text = claudeCodeCommand;
    }

    private void CopyButton_OnClick(object sender, RoutedEventArgs e)
    {
        CopyAndConfirm((Button)sender, ConfigTextBox.Text);
    }

    private void CopyClaudeButton_OnClick(object sender, RoutedEventArgs e)
    {
        CopyAndConfirm((Button)sender, ClaudeCommandTextBox.Text);
    }

    /// <summary>Copies the text and shows the outcome on the button for a moment instead of a message box.</summary>
    private static async void CopyAndConfirm(Button button, string text)
    {
        var caption = button.Tag as string ?? button.Content as string;
        button.Tag = caption;
        button.IsEnabled = false;
        var copied = await ClipboardText.TrySetTextAsync(text, GetWindow(button));
        button.Content = copied ? "Copied \u2713" : "Clipboard busy, try again";
        button.IsEnabled = true;
        await Task.Delay(TimeSpan.FromSeconds(1.6));
        button.Content = caption;
    }
}
