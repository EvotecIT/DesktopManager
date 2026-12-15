using DesktopManager.App.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DesktopManager.App;

public sealed partial class MainWindow {
    private bool _commandOpen;
    private ContentDialog? _commandsDialog;
    private DesktopCommandAssistant? _assistant;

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

    private void StyleConfirmation(ContentDialog dialog) {
        dialog.PrimaryButtonStyle = (Style)Shell.Resources["ConfirmAction"];
        dialog.Resources["AccentButtonBackground"] = Shell.Resources["AccentFillColorDefaultBrush"];
        dialog.Resources["AccentButtonBackgroundPointerOver"] = Shell.Resources["AccentFillColorSecondaryBrush"];
        dialog.Resources["AccentButtonForeground"] = Shell.Resources["TextOnAccentFillColorPrimaryBrush"];
    }

    private async void OpenCommands(object sender, RoutedEventArgs args) {
        if (_commandOpen) { return; }
        _commandOpen = true;
        try {
            var assistant = new DesktopCommandAssistant();
            using var lifetime = new CancellationTokenSource();
            var token = lifetime.Token;
            var target = LiveTarget();
            if (target != null && !DisplayRecoverySession.EligibleTarget(target)) { target = null; }
            var displays = DisplayTile.Read(_monitors);
            var input = new TextBox { Header = "Command", PlaceholderText = "Move this window to monitor 3 top right", MaxLength = 256 };
            var preview = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
            var ask = new Button { Content = "Ask IntelligenceX", IsEnabled = false };
            var note = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var busy = new ProgressBar { IsIndeterminate = false, Visibility = Visibility.Collapsed };
            var examples = new TextBlock { TextWrapping = TextWrapping.Wrap,
                Text = "Try “center”, “check taskbar”, “identify displays”, “remember layout”, “preview layout” or “undo restore”." };
            var heading = new TextBlock { FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
            var card = new Border {
                CornerRadius = new CornerRadius(6), Padding = new Thickness(12),
                Background = DisplayMap.Brush(0x1266B7, 18),
                Child = new StackPanel { Spacing = 4, Children = { heading, preview } }
            };
            var content = new StackPanel { Spacing = 12, Children = { input, card, busy, examples, note, ask } };
            var dialog = new ContentDialog {
                XamlRoot = Shell.XamlRoot, Title = "Desktop commands", Content = content,
                RequestedTheme = Shell.ActualTheme, DefaultButton = ContentDialogButton.Primary,
                PrimaryButtonText = "Run", CloseButtonText = "Cancel", IsPrimaryButtonEnabled = false
            };
            StyleConfirmation(dialog);
            LocalDesktopCommand? command = null;
            DisplayTile? destination = null;
            void UpdatePreview(LocalDesktopCommand? suggestion = null) {
                command = suggestion ?? LocalDesktopCommand.Parse(input.Text);
                ask.IsEnabled = command == null && !string.IsNullOrWhiteSpace(input.Text) && !input.Text.Any(char.IsControl);
                bool suggested = suggestion != null;
                // Keep model suggestions out of the default Enter path.
                dialog.DefaultButton = suggested ? ContentDialogButton.None : ContentDialogButton.Primary;
                dialog.PrimaryButtonText = suggested ? "Apply suggestion" : "Run";
                heading.Text = suggested ? "IntelligenceX suggestion" : command != null ? "Local preview" :
                    string.IsNullOrWhiteSpace(input.Text) ? "Getting started" : "No local match";
                ask.Visibility = suggested ? Visibility.Collapsed : Visibility.Visible;
                examples.Visibility = command == null ? Visibility.Visible : Visibility.Collapsed;
                note.Text = suggested ? "Edit the command to discard this suggestion and start again."
                    : command != null ? "This command runs locally. No need to ask IntelligenceX."
                    : ask.IsEnabled ? "Ask IntelligenceX sends your command to ChatGPT. Leave out private information."
                    : "Enter a command to check it locally before asking IntelligenceX.";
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
                        DesktopCommandKind.CheckTaskbar => "Check the last active window against your Windows taskbar settings.",
                        DesktopCommandKind.Remember => "Replace the saved layout for these displays.",
                        DesktopCommandKind.Preview => "Show matching windows without moving them.",
                        DesktopCommandKind.Restore => "Review window moves before restoring.",
                        DesktopCommandKind.Undo => "Review the last restore before undoing it.",
                        DesktopCommandKind.Detect => "Refresh the monitor map.",
                        DesktopCommandKind.Identify => "Show display numbers briefly.",
                        DesktopCommandKind.PauseHotkeys => "Disable hotkeys in the current profile.",
                        DesktopCommandKind.ResumeHotkeys => "Enable hotkeys in the current profile.",
                        _ => input.Text.Length == 0 ? "Runs locally. Nothing changes until you choose Run." : "Try a local command or ask IntelligenceX for a suggestion."
                    };
                    dialog.IsPrimaryButtonEnabled = command != null;
                }

            }
            bool waiting = false;
            input.TextChanged += (_, _) => {
                if (!waiting) { UpdatePreview(); }
            };
            ask.Click += async (_, _) => {
                if (waiting || !ask.IsEnabled || token.IsCancellationRequested) { return; }
                waiting = true;
                string instruction = input.Text;
                input.IsReadOnly = true;
                ask.IsEnabled = false;
                dialog.IsPrimaryButtonEnabled = false;
                heading.Text = "Asking IntelligenceX";
                note.Text = "Only the command you entered is sent with the command vocabulary.";
                examples.Visibility = Visibility.Collapsed;
                busy.Visibility = Visibility.Visible;
                busy.IsIndeterminate = true;
                preview.Text = "Waiting for a suggestion. Cancel stops the request.";
                var clock = System.Diagnostics.Stopwatch.StartNew();
                try {
                    var suggestion = await assistant.Suggest(instruction, token);
                    if (token.IsCancellationRequested || _exitRequested || input.Text != instruction) { return; }
                    AssistantTiming.Text = $"Last IntelligenceX request   {clock.ElapsedMilliseconds} ms";
                    AssistantTiming.Visibility = Visibility.Visible;
                    UpdatePreview(suggestion);
                    if (suggestion == null) {
                        preview.Text = "No supported suggestion. Rephrase as a single action.";
                    }
                } catch (Exception ex) {
                    if (!token.IsCancellationRequested && !_exitRequested) {
                        UpdatePreview();
                        preview.Text = ex is OperationCanceledException ? "IntelligenceX timed out. Try again." :
                            "IntelligenceX unavailable. Check PowerShell 7, Invoke-IntelligenceXChat and your ChatGPT login.";
                    }
                } finally {
                    if (!token.IsCancellationRequested && !_exitRequested) {
                        waiting = false;
                        input.IsReadOnly = false;
                        busy.IsIndeterminate = false;
                        busy.Visibility = Visibility.Collapsed;
                    }
                }
            };
            dialog.Closing += (_, _) => lifetime.Cancel();
            dialog.Opened += (_, _) => input.Focus(FocusState.Programmatic);
            UpdatePreview();
            ContentDialogResult choice;
            // A restore or undo can open another confirmation. End the host before that wait.
            using (assistant) {
                _assistant = assistant;
                _commandsDialog = dialog;
                choice = await dialog.ShowAsync();
            }
            _commandsDialog = null;
            _assistant = null;
            if (choice != ContentDialogResult.Primary || command == null || _exitRequested) { return; }
            DisplayRecoverySession.RequireUnlocked();
            switch (command.Kind) {
                case DesktopCommandKind.CheckTaskbar:
                    CheckTaskbar(sender, args);
                    break;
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
            _commandsDialog = null;
            _assistant = null;
            _commandOpen = false;
        }
    }
}
