using DesktopManager.App.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DesktopManager.App;

public sealed partial class MainWindow {
    private bool _commandOpen;

    private static string DescribePlacement(string title, DisplayTile display, string position) {
        string destination = $"display {display.Number}";
        if (!string.Equals(display.Label, position, StringComparison.OrdinalIgnoreCase)) {
            destination += $" ({display.Label})";
        }
        return position switch {
            "Center" => $"Center “{title}” on {destination}.",
            "Maximize" => $"Maximize “{title}” on {destination}.",
            _ => $"Move “{title}” to the {position.ToLowerInvariant().Replace(' ', '-')} of {destination}."
        };
    }

    private void MeasureParsing(object sender, RoutedEventArgs args) {
        var result = DesktopCommandBenchmark.Run();
        ParsingResults.Text = $"First parse {result.FirstMicroseconds:F2} µs · Warm median {result.MedianMicroseconds:F2} µs · P95 {result.P95Microseconds:F2} µs\n" +
            $"{result.Correct}/{result.Samples} correct · {result.WrongTargets} wrong targets · {result.UnexpectedAccepts} unexpected accepts";
        ParsingResults.Visibility = Visibility.Visible;
    }

    private async void OpenCommands(object sender, RoutedEventArgs args) {
        if (_commandOpen) { return; }
        _commandOpen = true;
        try {
            var target = LiveTarget();
            if (target != null && !DisplayRecoverySession.EligibleTarget(target)) { target = null; }
            var displays = DisplayTile.Read(_monitors);
            var input = new TextBox { Header = "Local command", PlaceholderText = "Move this window to monitor 3 top right", MaxLength = 256 };
            var preview = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
            var content = new StackPanel { Spacing = 12, Children = {
                input, preview,
                new TextBlock { TextWrapping = TextWrapping.Wrap, Text = "Try “center”, “identify displays”, “pause hotkeys”, “remember layout”, “preview layout”, “restore displays” or “undo restore”." }
            } };
            var dialog = new ContentDialog {
                XamlRoot = Shell.XamlRoot, Title = "Desktop commands", Content = content,
                RequestedTheme = Shell.ActualTheme, DefaultButton = ContentDialogButton.Primary,
                PrimaryButtonText = "Run", CloseButtonText = "Cancel", IsPrimaryButtonEnabled = false
            };
            // The default action uses WinUI's accent style inside a separate popup.
            dialog.Resources["AccentButtonBackground"] = Shell.Resources["AccentFillColorDefaultBrush"];
            dialog.Resources["AccentButtonBackgroundPointerOver"] = Shell.Resources["AccentFillColorSecondaryBrush"];
            dialog.Resources["AccentButtonForeground"] = Shell.Resources["TextOnAccentFillColorPrimaryBrush"];
            LocalDesktopCommand? command = null;
            DisplayTile? destination = null;
            void UpdatePreview() {
                command = LocalDesktopCommand.Parse(input.Text);
                destination = null;
                if (command?.Kind == DesktopCommandKind.Place) {
                    var requested = command.Display;
                    destination = displays.SingleOrDefault(d => requested.HasValue ? d.Number == requested : d.Item.Monitor.Index == target?.MonitorIndex);
                    preview.Text = target == null ? "Activate another window first."
                        : destination == null ? "That display is unavailable."
                        : DescribePlacement(target.Title, destination, command.Position!);
                    dialog.IsPrimaryButtonEnabled = target != null && destination != null;
                } else {
                    preview.Text = command?.Kind switch {
                        DesktopCommandKind.Remember => "Replace the saved layout for these displays.",
                        DesktopCommandKind.Preview => "Show matching windows without moving them.",
                        DesktopCommandKind.Restore => "Review window moves before restoring.",
                        DesktopCommandKind.Undo => "Review the last restore before undoing it.",
                        DesktopCommandKind.Detect => "Refresh the monitor map.",
                        DesktopCommandKind.Identify => "Show display numbers briefly.",
                        DesktopCommandKind.PauseHotkeys => "Disable hotkeys in the current profile.",
                        DesktopCommandKind.ResumeHotkeys => "Enable hotkeys in the current profile.",
                        _ => input.Text.Length == 0 ? "Runs locally. Nothing changes until you choose Run." : "Enter one supported command."
                    };
                    dialog.IsPrimaryButtonEnabled = command != null;
                }
            }
            input.TextChanged += (_, _) => UpdatePreview();
            dialog.Opened += (_, _) => input.Focus(FocusState.Programmatic);
            UpdatePreview();
            if (await dialog.ShowAsync() != ContentDialogResult.Primary || command == null || _exitRequested) { return; }
            DisplayRecoverySession.RequireUnlocked();
            switch (command.Kind) {
                case DesktopCommandKind.Place:
                    if (target != null && destination != null) { Place(command.Position!, destination, target); }
                    break;
                case DesktopCommandKind.Detect:
                case DesktopCommandKind.Identify:
                    Navigate("Monitors");
                    DetectDisplays(sender, args);
                    if (command.Kind == DesktopCommandKind.Identify) { IdentifyDisplays(sender, args); }
                    break;
                case DesktopCommandKind.PauseHotkeys:
                case DesktopCommandKind.ResumeHotkeys:
                    bool enable = command.Kind == DesktopCommandKind.ResumeHotkeys;
                    if (enable == _profile.Enabled || TrySetHotkeysEnabled(enable)) {
                        AddLog(enable ? "Hotkeys enabled." : "Hotkeys paused.");
                    }
                    break;
                default:
                    Navigate("Workspace");
                    await WorkspacePanel.RunDisplayAction(command.Kind switch {
                        DesktopCommandKind.Remember => DisplayAction.Remember,
                        DesktopCommandKind.Preview => DisplayAction.Preview,
                        DesktopCommandKind.Restore => DisplayAction.Restore,
                        DesktopCommandKind.Undo => DisplayAction.Undo,
                        _ => throw new InvalidOperationException("Unsupported command.")
                    });
                    break;
            }
        } catch (Exception ex) {
            AddLog($"Command unavailable. {ex.Message}", true);
        } finally {
            _commandOpen = false;
        }
    }
}
