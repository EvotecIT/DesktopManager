using DesktopManager.App.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DesktopManager.App;

public sealed partial class MainWindow {
    private bool _commandOpen;
    private ContentDialog? _commandsDialog;
    private CancellationTokenSource? _listening;
    private DesktopCommandAssistant? _assistant;

    private static string PlacementName(string position) => position switch {
        "Top" or "Bottom" or "Left" or "Right" => position + " half",
        "Center" => "Centered",
        "Maximize" => "Maximized",
        _ => position.Replace(' ', '-').ToLowerInvariant() + " quarter"
    };

    private static string DescribePlacement(string title, DisplayTile display, string position) =>
        $"Move “{title}” to display {display.Number} · {PlacementName(position)}.";

    private void MeasureParsing(object sender, RoutedEventArgs args) {
        var result = DesktopCommandBenchmark.Run();
        ParsingResults.Text = $"First parse {result.FirstMicroseconds:F1} µs · Warm median {result.MedianMicroseconds:F1} µs · P95 {result.P95Microseconds:F1} µs\n" +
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
        if (_commandOpen || _benchmarkRun != null) { return; }
        _commandOpen = true;
        try {
            var assistant = new DesktopCommandAssistant();
            using var lifetime = new CancellationTokenSource();
            var token = lifetime.Token;
            var target = LiveTarget();
            if (target != null && !DisplayRecoverySession.EligibleTarget(target)) { target = null; }
            var displays = DisplayTile.Read(_monitors);
            var displayNumbers = displays.Select(d => d.Number).Where(n => n is >= 1 and <= 128).ToArray();
            var input = new TextBox { Header = "Command", PlaceholderText = "Move this window to top right", MaxLength = 1024, TextWrapping = TextWrapping.Wrap, MaxHeight = 126 };
            var warning = new InfoBar { IsClosable = false, Severity = InfoBarSeverity.Warning };
            var custom = LoadCommands(warning);
            var manage = new Button { Content = "My commands", IsEnabled = !warning.IsOpen };
            var listen = new Button { Content = "Listen once" };
            const string guidance = "Listen once uses your microphone locally. Start speaking within 5 seconds.";
            var voiceHelp = new TextBlock { TextWrapping = TextWrapping.Wrap, Text = guidance };
            var toolbar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { listen, manage } };
            var preview = new TextBlock { TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
            var ask = new Button { Content = "Ask IntelligenceX", IsEnabled = false };
            var note = new TextBlock { TextWrapping = TextWrapping.Wrap };
            var busy = new ProgressRing { Width = 24, Height = 24, IsActive = false,
                Foreground = (Microsoft.UI.Xaml.Media.Brush)Shell.Resources["AccentFillColorDefaultBrush"] };
            var activity = new Grid { VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed,
                Children = {
                    new Microsoft.UI.Xaml.Shapes.Ellipse { Width = 21, Height = 21, StrokeThickness = 2,
                        Stroke = busy.Foreground, Opacity = 0.25 },
                    busy
                }
            };
            var examples = new TextBlock { TextWrapping = TextWrapping.Wrap,
                Text = displayNumbers.Length < 2 ? "Try “identify displays” or “center”." :
                    $"Try “launch notepad” or “place code monitor {displayNumbers[0]} left | place msedge monitor {displayNumbers[1]} right”." };
            var heading = new TextBlock { VerticalAlignment = VerticalAlignment.Center, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold };
            var card = new Border {
                CornerRadius = new CornerRadius(6), Padding = new Thickness(12),
                Background = DisplayMap.Brush(0x1266B7, 18),
                Child = new StackPanel { Spacing = 4, Children = {
                    new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { activity, heading } }, preview, examples
                } }
            };
            var content = new StackPanel { Spacing = 12, MinWidth = 412, Children = { input, toolbar, voiceHelp, warning, card, note, ask } };
            var dialog = new ContentDialog {
                XamlRoot = Shell.XamlRoot, Title = "Desktop commands", Content = new ScrollViewer { Content = content, MaxHeight = 460 },
                RequestedTheme = Shell.ActualTheme, DefaultButton = ContentDialogButton.Primary,
                PrimaryButtonText = "Run", CloseButtonText = "Cancel", IsPrimaryButtonEnabled = false
            };
            StyleConfirmation(dialog);
            LocalDesktopCommand? command = null;
            DisplayTile? destination = null;
            LocalDesktopCommand[] sequence = [];
            string[] labels = [];
            string previewInput = "";
            string PlacementPreview(LocalDesktopCommand placement) {
                var requested = placement.Display;
                destination = displays.SingleOrDefault(d => requested.HasValue ? d.Number == requested : d.Item.Monitor.Index == target?.MonitorIndex);
                return target == null ? "Activate another window first."
                    : destination == null ? "That display is unavailable."
                    : DescribePlacement(target.Title, destination, placement.Position!);
            }
            var main = dialog.Content;
            string? transcript = null;
            string[]? proposal = null;
            void UpdatePreview(string[]? proposed = null) {
                var suggestion = proposed is { Length: 1 } ? LocalDesktopCommand.Parse(proposed[0]) : null;
                bool spoken = transcript != null && transcript == input.Text;
                voiceHelp.Visibility = spoken || proposed != null ? Visibility.Collapsed : Visibility.Visible;
                if (spoken) {
                    dialog.ClearValue(ContentDialog.PrimaryButtonStyleProperty);
                } else {
                    dialog.PrimaryButtonStyle = (Style)Shell.Resources["ConfirmAction"];
                }
                proposal = proposed;
                previewInput = input.Text;
                destination = null;
                labels = proposed ?? custom.Steps(input.Text);
                if (labels.Length == 0) { labels = DesktopWorkflow.Parse(input.Text, false) ?? []; }
                sequence = [];
                if (labels.Length > 1 || (labels.Length == 1 && LocalDesktopCommand.Parse(labels[0])?.Application != null)) {
                    voiceHelp.Visibility = Visibility.Collapsed;
                    sequence = labels.Select(label => LocalDesktopCommand.Parse(label)!).ToArray();
                    command = null;
                    ask.IsEnabled = false;
                    ask.Visibility = examples.Visibility = Visibility.Collapsed;
                    dialog.DefaultButton = ContentDialogButton.None;
                    bool apps = sequence.Any(step => step.Application != null);
                    dialog.PrimaryButtonText = apps ? "Review targets" : proposed != null ? "Apply plan" : "Run sequence";
                    heading.Text = proposed != null ? "IntelligenceX plan" : spoken ? "Voice preview" : "Local workflow";
                    preview.Text = string.Join("\n", sequence.Select((step, index) => $"{index + 1}. " +
                        (step.Kind == DesktopCommandKind.Place ? PlacementPreview(step) :
                         step.Kind == DesktopCommandKind.Restore ? "Review and confirm saved window positions." :
                         step.Kind == DesktopCommandKind.Undo ? "Review and confirm undoing the last restore." : DescribeStep(step))));
                    dialog.IsPrimaryButtonEnabled = !sequence.Any(step => step.Kind == DesktopCommandKind.Place)
                        || (target != null && destination != null);
                    note.Text = apps ? "Review the windows and launch paths before running. Use My commands to edit and save these steps."
                        : "Runs locally in order. A failure or cancellation stops the sequence. Earlier changes remain.";
                    if (!manage.IsEnabled && warning.IsOpen && apps) {
                        note.Text = "Review the windows and launch paths before running.";
                    }
                    if (sequence.Any(CannotVerifyHotkeys)) {
                        dialog.IsPrimaryButtonEnabled = false;
                        note.Text = "The native hotkey host cannot confirm changes. Run pause or resume separately.";
                    }
                    return;
                }
                var mapped = proposed == null ? custom.Lookup(input.Text) : null;
                command = suggestion ?? LocalDesktopCommand.Parse(mapped ?? input.Text);
                ask.IsEnabled = input.Text.Length <= 256 && command == null && !input.Text.Contains('|') && !string.IsNullOrWhiteSpace(input.Text) && !input.Text.Any(char.IsControl);
                bool suggested = suggestion != null;
                // Keep voice and model suggestions out of the default Enter path.
                dialog.DefaultButton = suggested || spoken ? ContentDialogButton.None : ContentDialogButton.Primary;
                bool reviewMoves = command?.Kind is DesktopCommandKind.Restore or DesktopCommandKind.Undo;
                dialog.PrimaryButtonText = command?.Kind == DesktopCommandKind.BackToWork ? "Review workspace" : suggested ? "Apply suggestion" : reviewMoves ? "Review moves" : "Run";
                heading.Text = suggested ? "IntelligenceX suggestion" : spoken ? "Voice preview" : mapped != null ? "Saved command" : command != null ? "Local preview" :
                    string.IsNullOrWhiteSpace(input.Text) ? "Getting started" : "No local match";
                ask.Visibility = suggested || spoken || mapped != null ? Visibility.Collapsed : Visibility.Visible;
                examples.Visibility = command == null ? Visibility.Visible : Visibility.Collapsed;
                note.Text = reviewMoves && !suggested ? (mapped == null ? "" : $"Saved command “{mapped}”. ") + "No windows move until you confirm."
                    : mapped != null ? $"Runs “{mapped}” locally. Check the preview and choose Run."
                    : spoken ? "Check what Windows heard before choosing Run."
                    : suggested ? "Edit the command to discard this suggestion and start again."
                    : command != null ? "This command runs locally. No need to ask IntelligenceX."
                    : input.Text.Length > 256 ? "Use up to 256 characters for IntelligenceX."
                    : ask.IsEnabled ? "Ask IntelligenceX sends your text and the command vocabulary to ChatGPT. Leave out private information."
                    : "Enter a command to check it locally before asking IntelligenceX.";
                if (command?.Kind == DesktopCommandKind.Place) {
                    preview.Text = PlacementPreview(command);
                    dialog.IsPrimaryButtonEnabled = target != null && destination != null;
                } else {
                    preview.Text = command != null ? DescribeStep(command)
                        : input.Text.Length == 0 ? "Runs locally. Nothing changes until you choose Run." : input.Text.Contains('|') ? "Check each step. Use up to eight built-in commands separated by |." : "Try a local command or ask IntelligenceX for a plan.";
                    dialog.IsPrimaryButtonEnabled = command != null;
                }
            }
            bool waiting = false;
            input.TextChanged += (_, _) => {
                if (!waiting) {
                    if (input.Text != transcript) { transcript = null; }
                    voiceHelp.Text = guidance;
                    UpdatePreview();
                }
            };
            manage.Click += (_, _) => {
                if (waiting || token.IsCancellationRequested) { return; }
                dialog.Title = "My commands";
                dialog.IsPrimaryButtonEnabled = false;
                dialog.PrimaryButtonText = "";
                dialog.DefaultButton = ContentDialogButton.None;
                dialog.CloseButtonText = "Back to preview";
                command = null;
                dialog.Content = CommandEditor(custom, labels, displayNumbers, (saved, selection) => {
                    custom = saved;
                    dialog.Title = "Desktop commands";
                    dialog.Content = main;
                    dialog.CloseButtonText = "Cancel";
                    if (selection != null) {
                        input.Text = selection;
                        transcript = null;
                    }
                    UpdatePreview(selection == null && input.Text == previewInput ? proposal : null);
                    input.Focus(FocusState.Programmatic);
                });
            };
            dialog.CloseButtonClick += (_, e) => {
                if (dialog.Content == main) { return; }
                e.Cancel = true;
                custom = LoadCommands(warning);
                manage.IsEnabled = !warning.IsOpen;
                dialog.Content = main;
                dialog.Title = "Desktop commands";
                dialog.CloseButtonText = "Cancel";
                UpdatePreview(input.Text == previewInput ? proposal : null);
                input.Focus(FocusState.Programmatic);
            };
            listen.Click += async (_, _) => {
                if (_listening != null) {
                    _listening.Cancel();
                    return;
                }
                if (waiting || token.IsCancellationRequested) { return; }
                using var capture = CancellationTokenSource.CreateLinkedTokenSource(token);
                _listening = capture;
                waiting = true;
                command = null;
                dialog.DefaultButton = ContentDialogButton.None;
                dialog.IsPrimaryButtonEnabled = false;
                ask.IsEnabled = manage.IsEnabled = false;
                input.IsReadOnly = true;
                input.Opacity = 0.5;
                listen.Content = "Stop listening";
                heading.Text = "Listening locally";
                preview.Text = "Say one command. You can review it before running.";
                note.Text = "Audio stays on this PC.";
                activity.Visibility = Visibility.Visible;
                busy.IsActive = true;
                voiceHelp.Visibility = Visibility.Visible;
                voiceHelp.Text = "Speak now or choose Stop listening.";
                examples.Visibility = Visibility.Collapsed;
                ask.Visibility = Visibility.Collapsed;
                string? error = null;
                try {
                    string heard = await Cli.InspectorAssistant.Listen(custom.VoicePhrases(displayNumbers), capture.Token);
                    capture.Token.ThrowIfCancellationRequested();
                    if (token.IsCancellationRequested || _exitRequested) { return; }
                    input.Text = heard;
                    transcript = heard;
                } catch (OperationCanceledException) when (capture.IsCancellationRequested) {
                    error = "Listening stopped.";
                } catch (Cli.CommandLineException ex) {
                    error = ex.Message;
                } catch (Exception) {
                    error = "Could not listen. Check Windows speech recognition and microphone access.";
                } finally {
                    _listening = null;
                    if (!token.IsCancellationRequested && !_exitRequested) {
                        waiting = false;
                        input.IsReadOnly = false;
                        input.Opacity = 1;
                        listen.Content = "Listen once";
                        manage.IsEnabled = !warning.IsOpen;
                        busy.IsActive = false;
                        activity.Visibility = Visibility.Collapsed;
                        UpdatePreview();
                        if (error != null) { voiceHelp.Visibility = Visibility.Visible; }
                        voiceHelp.Text = error ?? guidance;
                    }
                }
            };
            ask.Click += async (_, _) => {
                if (waiting || !ask.IsEnabled || token.IsCancellationRequested) { return; }
                waiting = true;
                listen.IsEnabled = manage.IsEnabled = false;
                string instruction = input.Text;
                input.IsReadOnly = true;
                ask.IsEnabled = false;
                dialog.IsPrimaryButtonEnabled = false;
                heading.Text = "Asking IntelligenceX";
                note.Text = "Only the command you entered is sent with the command vocabulary.";
                examples.Visibility = Visibility.Collapsed;
                activity.Visibility = Visibility.Visible;
                busy.IsActive = true;
                preview.Text = "Waiting for a suggestion. Cancel stops the request.";
                var clock = System.Diagnostics.Stopwatch.StartNew();
                try {
                    var suggestion = await assistant.Plan(instruction, token);
                    if (token.IsCancellationRequested || _exitRequested || input.Text != instruction) { return; }
                    AssistantTiming.Text = $"Last IntelligenceX request   {clock.ElapsedMilliseconds} ms";
                    AssistantTiming.Visibility = Visibility.Visible;
                    UpdatePreview(suggestion);
                    if (suggestion == null) {
                        preview.Text = "No supported plan. Name the apps, display numbers and actions more explicitly.";
                    }
                } catch (Exception ex) {
                    if (!token.IsCancellationRequested && !_exitRequested) {
                        UpdatePreview();
                        preview.Text = ex is InvalidDataException ? "IntelligenceX returned an unsupported plan. Try fewer steps or name the apps and displays explicitly." : AssistantError(ex);
                    }
                } finally {
                    if (!token.IsCancellationRequested && !_exitRequested) {
                        waiting = false;
                        listen.IsEnabled = true;
                        manage.IsEnabled = !warning.IsOpen;
                        input.IsReadOnly = false;
                        busy.IsActive = false;
                        activity.Visibility = Visibility.Collapsed;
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
            if (choice != ContentDialogResult.Primary || _exitRequested || previewInput != input.Text || dialog.Content != main || waiting) { return; }
            if (sequence.Length > 0) {
                await RunSequence(sequence, labels, target, destination, displays, sender, args);
            } else if (command != null) {
                await RunCommandStep(command, target, destination, sender, args);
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
