using DesktopManager.App.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DesktopManager.App;

public sealed partial class MainWindow {
    private static string DescribeStep(LocalDesktopCommand command) => command.Kind switch {
        DesktopCommandKind.Place => $"Move the active window to {(command.Display.HasValue ? $"display {command.Display}" : "its current display")} · {PlacementName(command.Position!)}.",
        DesktopCommandKind.PlaceApp => $"Move an existing {command.Application} window to display {command.Display} · {PlacementName(command.Position!)}.",
        DesktopCommandKind.Launch => $"Launch {WorkflowApplication.Resolve(command.Application!).Name}" +
            (command.Display.HasValue ? $" on display {command.Display} · {PlacementName(command.Position!)}." : "."),
        DesktopCommandKind.CheckTaskbar => "Check the last active window against your Windows taskbar settings.",
        DesktopCommandKind.BackToWork => "Review saved window positions and choose which missing apps to open.",
        DesktopCommandKind.Remember => "Replace the saved layout for these displays.",
        DesktopCommandKind.Preview => "Show matching windows without moving them.",
        DesktopCommandKind.Restore => "See which windows would return to their saved positions.",
        DesktopCommandKind.Undo => "See which windows would return to their positions before the last restore.",
        DesktopCommandKind.Detect => "Refresh the monitor map.",
        DesktopCommandKind.Identify => "Show display numbers briefly.",
        DesktopCommandKind.PauseHotkeys => "Disable hotkeys in the current profile.",
        DesktopCommandKind.ResumeHotkeys => "Enable hotkeys in the current profile.",
        _ => throw new InvalidOperationException("Unsupported command.")
    };

    // The external host queues a request but does not confirm registration to this client.
    private bool CannotVerifyHotkeys(LocalDesktopCommand command) =>
        (command.Kind is DesktopCommandKind.PauseHotkeys or DesktopCommandKind.ResumeHotkeys) &&
        string.Equals(_profile.HotkeyBackend, HotkeyBackendKinds.NativeHotkeyHost, StringComparison.OrdinalIgnoreCase) &&
        _profile.Functions?.Any(function => function?.Enabled != false) != false;

    // Only rebase the reviewed window on a verified move made by this sequence.
    // The following placement still compares against this snapshot at execution time.
    private WindowInfo? AfterRecovery(WindowInfo expected, WindowLayoutMatch move, WindowInfo previous) {
        var before = move.Window;
        if (previous.Handle != expected.Handle) { return expected; }
        // Invalidate a stale target even if recovery happens to put it back at the reviewed coordinates.
        if (before == null || before.Handle != expected.Handle || before.ThreadId != expected.ThreadId ||
            before.ProcessId != expected.ProcessId || before.Title != expected.Title || before.State != expected.State ||
            previous.MonitorIndex != expected.MonitorIndex || previous.State != expected.State ||
            previous.Left != expected.Left || previous.Top != expected.Top ||
            previous.Right != expected.Right || previous.Bottom != expected.Bottom) {
            return null;
        }
        var live = _desktop.GetWindow(expected.Handle, false, false, false, false);
        if (live == null || live.ProcessId != expected.ProcessId || live.ThreadId != expected.ThreadId ||
            live.Title != expected.Title) { return null; }
        WindowPosition position;
        try {
            position = new WindowManager().GetWindowPosition(live);
        } catch (InvalidOperationException) when (
            MonitorNativeMethods.GetWindowThreadProcessId(live.Handle, out uint pid) != live.ThreadId || pid != live.ProcessId) {
            // The window closed or was replaced between the identity and geometry reads.
            return null;
        }
        position.ThreadId = live.ThreadId;
        return WorkspaceWindowPlacement.TryCapture(position) && DisplayRecoveryPlan.SameWindow(before, position) &&
            DisplayRecoveryPlan.SamePlacement(move.SavedWindow, position) ? live : null;
    }

    private async Task RunSequence(LocalDesktopCommand[] commands, string[] labels, WindowInfo? target,
        DisplayTile? destination, IReadOnlyList<DisplayTile> displays, object sender, RoutedEventArgs args) {
        AppStep?[]? bindings = null;
        if (commands.Any(step => step.Application != null)) {
            bindings = await ReviewTargets(commands, target, destination, displays);
            if (bindings == null || _exitRequested) { return; }
        }
        int completed = 0;
        var outcomes = new List<string>();
        if (bindings != null) {
            bool unlocked = false;
            try {
                DisplayRecoverySession.RequireUnlocked();
                unlocked = true;
                VerifyTargets(bindings);
            } catch (Exception ex) {
                AddLog($"Workflow unavailable. {ex.Message}", true);
                outcomes.Add(unlocked
                    ? "A window, display or installation changed during review. Preview the workflow again."
                    : "Return to the active Windows session, unlock it and review the workflow again.");
            }
        }
        bool targetChanged = false;
        void Moved(WindowLayoutMatch move, WindowInfo previous) {
            if (bindings == null) {
                if (destination != null && target != null) { target = AfterRecovery(target, move, previous); }
                return;
            }
            for (int i = completed + 1; i < bindings.Length; i++) {
                if (bindings[i] is { Existing: { } existing } binding && previous.Handle == existing.Window.Handle) {
                    var updated = AfterRecovery(existing.Window, move, previous);
                    if (updated == null) {
                        targetChanged = true;
                        return;
                    }
                    bindings[i] = binding with { Existing = existing with { Window = updated } };
                }
            }
        }
        bool ready = outcomes.Count == 0;
        while (ready && completed < commands.Length) {
            if (_exitRequested) { return; }
            var command = commands[completed];
            bool success;
            try {
                success = bindings?[completed] is { } binding
                    ? await RunAppStep(command, binding)
                    : !CannotVerifyHotkeys(command) && await RunCommandStep(command, target, destination, sender, args, Moved);
            } catch (Exception ex) {
                AddLog($"Step {completed + 1} failed. {ex.Message}", true);
                success = false;
            }
            outcomes.Add($"{completed + 1}. {labels[completed]} · {(success ? "Done" : "Stopped")}");
            if (!success) {
                if (command.Kind == DesktopCommandKind.Launch) {
                    outcomes.Add("Check whether the app opened. If it reused another process, choose its existing window in a new plan.");
                }
                break;
            }
            completed++;
            if (targetChanged) {
                outcomes.Add("A selected window changed before or during recovery. Review the targets again.");
                break;
            }
        }
        if (_exitRequested) { return; }
        bool done = completed == commands.Length;
        string status = $"{completed} of {commands.Length} steps completed";
        AddLog(status, !done);
        if (!done && ready) {
            outcomes.Add("A step was cancelled, unavailable or could not be verified. No further steps ran. Earlier changes remain.");
        }
        _commandsDialog = new ContentDialog {
            XamlRoot = Shell.XamlRoot, RequestedTheme = Shell.ActualTheme, Title = status,
            Content = new ScrollViewer { MaxHeight = 360, Content = new TextBlock {
                Text = string.Join("\n", outcomes), TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true
            } },
            CloseButtonText = "Done"
        };
        await _commandsDialog.ShowAsync();
    }

    private async Task<bool> RunCommandStep(LocalDesktopCommand command, WindowInfo? target,
        DisplayTile? destination, object sender, RoutedEventArgs args, Action<WindowLayoutMatch, WindowInfo>? onVerified = null) {
        DisplayRecoverySession.RequireUnlocked();
        switch (command.Kind) {
            case DesktopCommandKind.CheckTaskbar:
                CheckTaskbar(sender, args);
                return true;
            case DesktopCommandKind.Place:
                return target != null && destination != null && Place(command.Position!, destination, target);
            case DesktopCommandKind.Detect:
            case DesktopCommandKind.Identify:
                Navigate("Monitors");
                DetectDisplays(sender, args);
                return _displays.Count > 0 && (command.Kind != DesktopCommandKind.Identify || ShowDisplayNumbers());
            case DesktopCommandKind.PauseHotkeys:
            case DesktopCommandKind.ResumeHotkeys:
                bool enable = command.Kind == DesktopCommandKind.ResumeHotkeys;
                if (enable != _profile.Enabled && !TrySetHotkeysEnabled(enable)) { return false; }
                if (_runtime.UnregisterFailed) {
                    AddLog("Windows could not release a hotkey. Restart DesktopManager before trying again.", true);
                    return false;
                }
                if (enable && !_hotkeysStarted) {
                    AddLog("Some hotkeys could not start. Check the profile and Diagnostics.", true);
                    return false;
                }
                AddLog(enable ? "Hotkeys enabled." : "Hotkeys paused.");
                return true;
            default:
                Navigate("Workspace");
                return await WorkspacePanel.RunDisplayAction(command.Kind switch {
                    DesktopCommandKind.Remember => DisplayAction.Remember,
                    DesktopCommandKind.BackToWork => DisplayAction.BackToWork,
                    DesktopCommandKind.Preview => DisplayAction.Preview,
                    DesktopCommandKind.Restore => DisplayAction.Restore,
                    DesktopCommandKind.Undo => DisplayAction.Undo,
                    _ => throw new InvalidOperationException("Unsupported command.")
                }, onVerified: onVerified);
        }
    }
}
