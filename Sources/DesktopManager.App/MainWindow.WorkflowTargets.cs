using DesktopManager.App.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Diagnostics;

namespace DesktopManager.App;

public sealed partial class MainWindow {
    private sealed record AppStep(DisplayTile? Display, WorkflowApplication? Launch, WorkflowWindow? Existing);

    private async Task<AppStep?[]?> ReviewTargets(LocalDesktopCommand[] commands, WindowInfo? target,
        DisplayTile? destination, IReadOnlyList<DisplayTile> displays) {
        var bindings = new AppStep?[commands.Length];
        var windows = commands.Any(step => step.Kind is DesktopCommandKind.PlaceApp or DesktopCommandKind.Place)
            ? WorkflowWindow.Read() : Array.Empty<WorkflowWindow>();
        var body = new StackPanel { Spacing = 12 };
        TextBlock Text(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        body.Children.Add(Text(commands.Count(step => step.Kind is DesktopCommandKind.Place or DesktopCommandKind.PlaceApp) > 1
            ? "Choose a different window for each placement. Check the launch paths before running."
            : "Check the selected targets on this PC before running."));
        var dialog = new ContentDialog {
            XamlRoot = Shell.XamlRoot, RequestedTheme = Shell.ActualTheme, Title = "Review workflow",
            Content = new ScrollViewer { Content = body, MaxHeight = 440, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
            PrimaryButtonText = "Run workflow", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.None
        };
        StyleConfirmation(dialog);
        var warning = new InfoBar { IsClosable = false, Severity = InfoBarSeverity.Warning };
        string? blocked = null;
        void Validate() {
            var selected = new HashSet<nint>();
            string? problem = blocked;
            foreach (var binding in bindings) {
                if (binding == null || binding.Launch != null) { continue; }
                if (binding.Existing == null) { problem ??= "Choose a window for each placement."; }
                else if (binding.Display == null) { problem ??= "The selected window’s display is unavailable."; }
                else if (!selected.Add(binding.Existing.Window.Handle)) { problem ??= "Choose distinct windows for these steps."; }
            }
            dialog.IsPrimaryButtonEnabled = problem == null;
            warning.Message = problem ?? "";
            warning.IsOpen = problem != null;
        }

        for (int i = 0; i < commands.Length; i++) {
            int index = i;
            var command = commands[i];
            var row = new StackPanel { Spacing = 5 };
            var title = Text($"{i + 1}. " + (command.Kind == DesktopCommandKind.Place
                ? DescribePlacement(target!.Title, destination!, command.Position!) : DescribeStep(command)));
            title.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            row.Children.Add(title);
            if (command.Kind == DesktopCommandKind.Launch) {
                var display = displays.SingleOrDefault(d => d.Number == command.Display);
                if (command.Display.HasValue && display == null) { blocked = $"Display {command.Display} is unavailable."; }
                var launch = WorkflowApplication.Resolve(command.Application!);
                bindings[i] = new(display, launch, null);
                row.Children.Add(Text(launch.Executable ?? "Installation not found."));
                if (launch.Key == "charmap" && display != null) {
                    blocked = "Character Map opens as a dialog. Use “launch charmap” without a placement.";
                }
                if (launch.Executable == null) { blocked = $"Could not find {launch.Name} in a supported location."; }
            } else if (command.Kind is DesktopCommandKind.Place or DesktopCommandKind.PlaceApp) {
                bool active = command.Kind == DesktopCommandKind.Place;
                var display = active ? destination : displays.SingleOrDefault(d => d.Number == command.Display);
                if (display == null) { blocked = $"Display {command.Display} is unavailable."; }
                var matches = windows.Where(w => active || w.Identity.ProcessName.Equals(command.Application, StringComparison.OrdinalIgnoreCase)).ToArray();
                int initial = active ? Array.FindIndex(matches, w => w.Window.Handle == target!.Handle) : matches.Length == 1 ? 0 : -1;
                // Keep the exact original preview for the active window, even if it moved during the dialog.
                if (active && initial >= 0) { matches[initial] = matches[initial] with { Window = target! }; }
                void Select(int selected) {
                    var existing = selected < 0 ? null : matches[selected];
                    var selectedDisplay = active && !command.Display.HasValue && existing != null
                        ? displays.SingleOrDefault(d => d.Item.Monitor.Index == existing.Window.MonitorIndex)
                        : display;
                    bindings[index] = new(selectedDisplay, null, existing);
                    title.Text = $"{index + 1}. " + (existing != null && selectedDisplay != null
                        ? DescribePlacement(existing.Window.Title, selectedDisplay, command.Position!) : DescribeStep(command));
                }
                Select(initial);
                string Label(WorkflowWindow match, int number) {
                    var current = displays.FirstOrDefault(tile => tile.Item.Monitor.Index == match.Window.MonitorIndex);
                    string screen = current == null ? "" : $" · currently on display {current.Number}";
                    return $"{match.Window.Title} · {match.Identity.ProcessName} #{number}{screen}";
                }
                if (matches.Length == 0 || (active && initial < 0)) {
                    row.Children.Add(Text("No matching window."));
                    blocked = active ? "The active window changed. Review the plan again."
                        : $"Open a window for {command.Application} and review the plan again.";
                } else if (matches.Length == 1) {
                    row.Children.Add(Text(Label(matches[0], 1)));
                } else {
                    var picker = new ComboBox { PlaceholderText = "Choose a window", HorizontalAlignment = HorizontalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Stretch };
                    Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(picker, $"Window for step {i + 1}");
                    for (int j = 0; j < matches.Length; j++) {
                        var item = new ComboBoxItem { Content = new TextBlock { Text = Label(matches[j], j + 1), TextWrapping = TextWrapping.Wrap } };
                        ToolTipService.SetToolTip(item, $"Window handle 0x{matches[j].Window.Handle:X}");
                        picker.Items.Add(item);
                    }
                    picker.SelectedIndex = initial;
                    picker.SelectionChanged += (_, _) => {
                        Select(picker.SelectedIndex);
                        Validate();
                    };
                    row.Children.Add(picker);
                }
            }
            body.Children.Add(new Border { Background = DisplayMap.Brush(0x1266B7, 16), CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10), Child = row });
        }
        body.Children.Add(warning);
        body.Children.Add(Text("A failed or cancelled step stops the workflow. Earlier changes and launched apps remain."));
        Validate();
        _commandsDialog = dialog;
        var choice = await dialog.ShowAsync();
        _commandsDialog = null;
        return choice == ContentDialogResult.Primary && dialog.IsPrimaryButtonEnabled && !_exitRequested ? bindings : null;
    }

    private static DisplayTile WorkflowDisplay(IReadOnlyList<DisplayTile> displays, DisplayTile expected) {
        var current = CurrentDisplay(displays, expected);
        if (current.Number != expected.Number || current.Item.Identity.StableKey != expected.Item.Identity.StableKey) {
            throw new InvalidOperationException("The selected display changed. Review the plan again.");
        }
        return current;
    }

    // Reject changes made during review before starting even an unrelated first step.
    private void VerifyTargets(AppStep?[] bindings) {
        DisplayRecoverySession.RequireUnlocked();
        var displays = DisplayTile.Read(_monitors);
        foreach (var binding in bindings) {
            binding?.Launch?.Verify();
            if (binding?.Display is not { } expected) { continue; }
            var tile = WorkflowDisplay(displays, expected);
            if (binding.Existing is { } selected) {
                selected.Verify();
                PlacementWindow(expected, tile, selected.Window, true);
            }
        }
    }

    private async Task<bool> RunAppStep(LocalDesktopCommand command, AppStep binding) {
        DisplayRecoverySession.RequireUnlocked();
        if (binding.Display != null) { WorkflowDisplay(DisplayTile.Read(_monitors), binding.Display); }
        if (binding.Existing is { } selected) {
            selected.Verify();
            return Place(command.Position!, binding.Display, selected.Window, named: true);
        }
        var app = binding.Launch!;
        var progress = new ContentDialog {
            XamlRoot = Shell.XamlRoot, RequestedTheme = Shell.ActualTheme, Title = $"Opening {app.Name}",
            Content = "Waiting for a window from the new process. Stopping leaves the app open.",
            CloseButtonText = "Stop", DefaultButton = ContentDialogButton.None
        };
        bool stopped = false;
        progress.Closing += (_, _) => stopped = true;
        _commandsDialog = progress;
        var closing = progress.ShowAsync();
        try {
            using var child = app.Start();
            int pid = child.Id;
            var timer = Stopwatch.StartNew();
            nint previous = 0;
            TimeSpan firstSeen = default;
            while (!stopped && !_exitRequested && timer.Elapsed < TimeSpan.FromSeconds(10)) {
                await Task.Delay(150);
                if (stopped || _exitRequested) { return false; }
                if (child.HasExited) { break; }
                var matches = _desktop.GetWindows(new WindowQueryOptions {
                    ProcessId = pid, IncludeCloaked = false, IncludeEmptyTitles = false, IncludeOwned = false, IsVisible = true
                });
                if (matches.Count != 1 || matches[0].ProcessId != pid) { previous = 0; continue; }
                var window = matches[0];
                if (previous != window.Handle) {
                    previous = window.Handle;
                    firstSeen = timer.Elapsed;
                    continue;
                }
                // Give short-lived splash windows time to yield to the main window.
                if (timer.Elapsed - firstSeen < TimeSpan.FromMilliseconds(600)) { continue; }
                if (child.HasExited) { break; }
                DisplayRecoverySession.RequireUnlocked();
                return binding.Display == null || Place(command.Position!, binding.Display, window, named: true);
            }
            return false;
        } finally {
            if (!stopped) { progress.Hide(); }
            await closing;
            _commandsDialog = null;
        }
    }
}
