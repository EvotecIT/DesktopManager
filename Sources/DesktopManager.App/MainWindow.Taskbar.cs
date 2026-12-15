using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DesktopManager.App;

public sealed partial class MainWindow {
    private Task<string>? _taskbarMove;
    private Task<string>? _abandonedMove;
    private bool _exitPrompt;

    private bool DeferTaskbarExit() {
        if (_taskbarMove is not { IsCompleted: false } pending || pending == _abandonedMove) { return false; }
        if (!_exitPrompt) {
            _exitPrompt = true;
            DispatcherQueue.TryEnqueue(async () => {
                try {
                    _flyout?.AppWindow.Hide();
                    ShowMainWindow();
                    if (pending.IsCompleted) { ExitFromTray(); return; }
                    var warning = new ContentDialog {
                        XamlRoot = Shell.XamlRoot, RequestedTheme = Shell.ActualTheme, Title = "A window move is still pending",
                        Content = "Exiting now could leave the window on the other display. Wait for it to return if possible.",
                        PrimaryButtonText = "Exit anyway", CloseButtonText = "Keep running", DefaultButton = ContentDialogButton.Close
                    };
                    if (await warning.ShowAsync() == ContentDialogResult.Primary) {
                        _abandonedMove = pending;
                        ExitFromTray();
                    }
                } catch (Exception) {
                    AddLog("A window move is pending. Close the open dialog before exiting.", true);
                } finally {
                    _exitPrompt = false;
                }
            });
        }
        return true;
    }

    private async void CheckTaskbar(object sender, RoutedEventArgs args) {
        try {
            DisplayRecoverySession.RequireUnlocked();
            var target = LiveTarget();
            var layout = DisplayArrangement.Read();
            var window = target == null || !DisplayRecoverySession.EligibleTarget(target) ? null : TaskbarRefresh.Capture(target);
            var placement = TaskbarPlacement.Read(layout, window == null ? null : target);
            var source = placement.WindowDisplay;
            var summary = new TextBlock { TextWrapping = TextWrapping.Wrap, MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis, FontSize = 16, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Text = window == null ? "Activate another window first." : source == 0 ? "Restore the window and check again." :
                    $"Display {source}   ·   {window.Title}" };
            string expected = placement.Buttons switch {
                TaskbarButtons.All => "All taskbars",
                TaskbarButtons.Primary => "Primary display only",
                TaskbarButtons.PrimaryAndWindow => "Primary display and the window’s display",
                TaskbarButtons.Window => "Only the display with the window",
                _ => "Unknown. Check Windows taskbar settings."
            };
            var bars = placement.Bars.Length == 0 ? "Unknown" : string.Join(", ", placement.Bars);
            var details = new Grid { RowSpacing = 6, ColumnSpacing = 18 };
            details.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            details.ColumnDefinitions.Add(new ColumnDefinition());
            void Fact(string name, string value) {
                int row = details.RowDefinitions.Count;
                details.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                var label = new TextBlock { Text = name, Foreground = DisplayMap.Brush(0x536279) };
                var fact = new TextBlock { Text = value, TextWrapping = TextWrapping.Wrap };
                Grid.SetRow(label, row);
                Grid.SetRow(fact, row);
                Grid.SetColumn(fact, 1);
                details.Children.Add(label);
                details.Children.Add(fact);
            }
            Fact("Primary display", placement.PrimaryDisplay.ToString());
            Fact("Taskbars", bars);
            Fact("Running apps", expected);
            var observed = new ComboBox { Header = "Where do you see this window’s thumbnail?", PlaceholderText = "Choose a display",
                HorizontalAlignment = HorizontalAlignment.Stretch, IsEnabled = source != 0 && placement.Bars.Length > 0 };
            foreach (int display in placement.Bars) {
                observed.Items.Add(new ComboBoxItem { Content = $"Display {display}", Tag = display });
            }
            var verdict = new InfoBar {
                IsOpen = true, IsClosable = false, Severity = InfoBarSeverity.Informational,
                Message = !observed.IsEnabled ? "Select a visible window and check that Explorer is showing the taskbars."
                    : "Hover over the app to check its thumbnail. A pinned icon or group can appear elsewhere."
            };
            var dialog = new ContentDialog {
                XamlRoot = Shell.XamlRoot, Title = "Check taskbar", RequestedTheme = Shell.ActualTheme,
                Content = new StackPanel { Spacing = 14, Children = { summary, details, observed, verdict } },
                PrimaryButtonText = "Move and return", IsPrimaryButtonEnabled = false,
                SecondaryButtonText = "Taskbar settings", CloseButtonText = "Close", DefaultButton = ContentDialogButton.None
            };
            StyleConfirmation(dialog);
            observed.SelectionChanged += (_, _) => {
                if (window == null || observed.SelectedItem is not ComboBoxItem { Tag: int display }) { return; }
                if (_taskbarMove is { IsCompleted: false }) {
                    verdict.Message = "A previous move is still pending. Check again when it finishes.";
                    dialog.IsPrimaryButtonEnabled = false;
                    return;
                }
                bool canMove = placement.TemporaryPosition(layout, window, display) != null;
                dialog.IsPrimaryButtonEnabled = canMove;
                var matches = placement.ExpectedOn(display);
                verdict.Severity = matches switch {
                    true => InfoBarSeverity.Success,
                    false => InfoBarSeverity.Warning,
                    _ => InfoBarSeverity.Informational
                };
                verdict.Title = matches == false ? "Unexpected taskbar" : "";
                verdict.Message = matches switch {
                    null => "Windows has not reported enough information to check this button.",
                    true => "That location agrees with the Windows setting.",
                    false when placement.Buttons == TaskbarButtons.Primary => "Windows is set to show running apps on the primary taskbar only.",
                    false when canMove => $"Move and return briefly shows the window on display {display}, then brings it back to display {source}. Moving or resizing it during the check can prevent its return.",
                    _ => "To try a move and return, use a normal window that fits on both displays at the same scale."
                };
            };
            bool closed = false;
            dialog.Closed += (_, _) => closed = true;
            dialog.PrimaryButtonClick += async (_, click) => {
                click.Cancel = true;
                if (_exitRequested || _taskbarMove is { IsCompleted: false } || window == null ||
                    observed.SelectedItem is not ComboBoxItem { Tag: int display }) { return; }
                dialog.IsPrimaryButtonEnabled = false;
                dialog.IsSecondaryButtonEnabled = false;
                observed.IsEnabled = false;
                verdict.Severity = InfoBarSeverity.Informational;
                verdict.Title = "";
                verdict.Message = "Moving the window and checking its return…";
                using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(6));
                try {
                    var current = LiveTarget();
                    var clock = System.Diagnostics.Stopwatch.StartNew();
                    var cancellation = limit.Token;
                    var move = _taskbarMove = Task.Run(() => {
                        try {
                            TaskbarRefresh.TryRefresh(layout, placement, window, current, display, cancellation);
                            return $"Window returned to display {source}. Position verified in {clock.ElapsedMilliseconds} ms. Check the thumbnail again to confirm where Explorer shows it.";
                        } catch (Exception ex) {
                            return ex.Message;
                        }
                    });
                    try {
                        await move.WaitAsync(limit.Token);
                    } catch (OperationCanceledException) {
                        if (!closed && !_exitRequested) {
                            verdict.Severity = InfoBarSeverity.Warning;
                            verdict.Message = "The move timed out and may still finish. Check the window before trying again.";
                        }
                    }
                    var result = await move;
                    if (!closed && !_exitRequested) {
                        verdict.Severity = InfoBarSeverity.Informational;
                        verdict.Message = result;
                    }
                } catch (Exception ex) {
                    if (!closed && !_exitRequested) { verdict.Message = ex.Message; }
                }
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Secondary && !_exitRequested) {
                if (!await Windows.System.Launcher.LaunchUriAsync(new Uri("ms-settings:taskbar"))) {
                    AddLog("Open Settings → Personalization → Taskbar.", true);
                }
            }
        } catch (Exception ex) {
            AddLog($"Taskbar check unavailable. {ex.Message}", true);
        }
    }
}
