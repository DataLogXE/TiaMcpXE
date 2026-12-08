// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0.
// If a copy of the MPL was not distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.

using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using TiaMcpXE.Bridge;
using TiaMcpXE.UI.Interop;

namespace TiaMcpXE.UI
{
    /// <summary>
    /// Detail view of one activity log entry, shown as an aside right of the activity list in the main window.
    /// The owner hides it on <see cref="CloseRequested"/> (close button or Esc).
    /// </summary>
    public partial class ActivityDetailPanel : UserControl
    {
        private readonly DispatcherTimer _feedbackTimer;

        public ActivityDetailPanel()
        {
            InitializeComponent();
            _feedbackTimer = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (s, e) =>
            {
                _feedbackTimer.Stop();
                FeedbackText.Text = string.Empty;
            }, Dispatcher);
            _feedbackTimer.Stop();
        }

        /// <summary>Raised when the user closes the panel with the close button or Esc.</summary>
        public event EventHandler CloseRequested;

        public McpActivityEntry Entry => DataContext as McpActivityEntry;

        public void ShowEntry(McpActivityEntry entry)
        {
            if (ReferenceEquals(DataContext, entry))
            {
                return;
            }

            DataContext = entry;
            ContentScroll.ScrollToTop();
            ResultTextBox.ScrollToHome();
            FeedbackText.Text = string.Empty;
        }

        private void Panel_OnPreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape)
            {
                CloseRequested?.Invoke(this, EventArgs.Empty);
                e.Handled = true;
                return;
            }

            // Ctrl+C copies the whole entry unless the user selected text in a field.
            if (e.Key == Key.C && Keyboard.Modifiers.HasFlag(ModifierKeys.Control)
                && !(Keyboard.FocusedElement is TextBox box && box.SelectionLength > 0))
            {
                if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
                {
                    CopyJson_OnClick(this, null);
                }
                else
                {
                    CopyText_OnClick(this, null);
                }

                e.Handled = true;
            }
        }

        private void Close_OnClick(object sender, RoutedEventArgs e)
        {
            CloseRequested?.Invoke(this, EventArgs.Empty);
        }

        private void CopyField_OnClick(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement element)
            {
                Copy(element.Tag as string, "Value copied");
            }
        }

        private void CopyResult_OnClick(object sender, RoutedEventArgs e)
        {
            Copy(Entry?.ResultDisplayText, "Result copied");
        }

        private void CopyText_OnClick(object sender, RoutedEventArgs e)
        {
            Copy(Entry?.ToText(), "Details copied as text");
        }

        private void CopyJson_OnClick(object sender, RoutedEventArgs e)
        {
            Copy(Entry?.ToJson(), "Details copied as JSON");
        }

        private void OpenResultFile_OnClick(object sender, RoutedEventArgs e)
        {
            var path = Entry?.ResultFilePath;
            if (!EnsureResultFileExists(path))
            {
                return;
            }

            StartShell(new ProcessStartInfo(path) { UseShellExecute = true }, path);
        }

        private void ShowResultFileInFolder_OnClick(object sender, RoutedEventArgs e)
        {
            var path = Entry?.ResultFilePath;
            if (!EnsureResultFileExists(path))
            {
                return;
            }

            StartShell(new ProcessStartInfo("explorer.exe", "/select,\"" + path + "\"") { UseShellExecute = true }, path);
        }

        private bool EnsureResultFileExists(string path)
        {
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                return true;
            }

            MessageBox.Show(
                Window.GetWindow(this),
                "The result file no longer exists (result files are cleaned up after some time):\n" + path,
                "TiaMcpXE",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
            return false;
        }

        private void StartShell(ProcessStartInfo startInfo, string path)
        {
            try
            {
                Process.Start(startInfo);
            }
            catch (Exception ex) when (ex is Win32Exception || ex is IOException || ex is InvalidOperationException)
            {
                MessageBox.Show(Window.GetWindow(this), "Could not open:\n" + path + "\n\n" + ex.Message, "TiaMcpXE", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }

        private async void Copy(string text, string feedback)
        {
            if (string.IsNullOrEmpty(text))
            {
                return;
            }

            var copied = await ClipboardText.TrySetTextAsync(text, Window.GetWindow(this));
            FeedbackText.Text = copied ? "✓ " + feedback : "Clipboard is busy, please copy again";
            FeedbackText.Foreground = (Brush)FindResource(copied ? "Brush.Success" : "Brush.Warning");
            _feedbackTimer.Stop();
            _feedbackTimer.Start();
        }
    }
}
