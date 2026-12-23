using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using System.Diagnostics;

namespace DesktopManager.App;

internal enum DisplayAction { Remember, Preview, Restore, Undo, Automatic, BackToWork }

public sealed partial class WorkspaceRecoveryPanel {
    private DisplayRecoverySession _session = new(Root);
    private DispatcherQueueTimer? _settleTimer;
    private CancellationTokenSource? _restore;
    private volatile bool _settling;
    private string? _sample;
    private int _attempts;
    private uint? _inputAtHint;

    internal void DisplayChanged() {
        if (!_started) { return; }
        if (!_settling) {
            try { _inputAtHint = DesktopSessionService.GetLastInputTick(); }
            catch (System.ComponentModel.Win32Exception) { _inputAtHint = null; }
        }
        _settling = true;
        _restore?.Cancel();
        _sample = null;
        _attempts = 0;
        DispatcherQueue.TryEnqueue(() => {
            if (!_started) { return; }
            if (_settleTimer == null) {
                _settleTimer = DispatcherQueue.CreateTimer();
                _settleTimer.Interval = TimeSpan.FromSeconds(2);
                _settleTimer.Tick += SampleDisplays;
            }
            _settleTimer.Stop();
            _settleTimer.Start();
        });
    }

    private async void SampleDisplays(DispatcherQueueTimer timer, object args) {
        if (!_started || !_settling || _busy) { return; }
        if (++_attempts > 30) {
            timer.Stop();
            _settling = false;
            _automaticCaptureReady = false;
            DisplaySummary.Text = "Automatic recovery paused. Check your displays and preview manually.";
            return;
        }
        try {
            var current = DisplayArrangement.Read();
            if (_sample != current.Key) {
                _sample = current.Key;
                return;
            }
            bool returned = _session.Armed && _session.Observe(current, _inputAtHint);
            timer.Stop();
            _settling = false;
            if (!returned) {
                if (_session.Armed) {
                    DisplaySummary.Text = $"{current.Displays.Count} connected. Remembered layouts are preserved.";
                }
                return;
            }
            if (_settings.RestoreOnReconnect && _inputAtHint == DesktopSessionService.GetLastInputTick()) {
                await RunDisplayAction(DisplayAction.Automatic, current);
            } else {
                DisplaySummary.Text = "Your displays are back. Preview the layout before restoring.";
            }
        } catch (Exception ex) {
            _sample = null;
            DisplaySummary.Text = ex.Message;
        }
    }

    private void RefreshChoices(object sender, object args) {
        var selected = (RemainingDisplay.SelectedItem as ComboBoxItem)?.Tag as string;
        try {
            var tiles = DisplayTile.Read(new Monitors());
            while (RemainingDisplay.Items.Count > 1) { RemainingDisplay.Items.RemoveAt(1); }
            RemainingDisplay.SelectedIndex = 0;
            foreach (var tile in tiles) {
                var choice = new ComboBoxItem { Content = $"{tile.Number} · {tile.Label}", Tag = tile.Item.Identity.StableKey };
                RemainingDisplay.Items.Add(choice);
                if (selected == tile.Item.Identity.StableKey) { RemainingDisplay.SelectedItem = choice; }
            }
        } catch (Exception ex) { DisplaySummary.Text = ex.Message; }
    }

    private void ResizeDisplayActions(object sender, SizeChangedEventArgs args) {
        var buttons = (StackPanel)sender;
        double required = buttons.Children.Sum(group => group.DesiredSize.Width) + buttons.Spacing;
        buttons.Orientation = args.NewSize.Width >= required ? Orientation.Horizontal : Orientation.Vertical;
    }

    private async void RememberClick(object sender, RoutedEventArgs args) => await RunDisplayAction(DisplayAction.Remember);
    private async void DisplayPreviewClick(object sender, RoutedEventArgs args) => await RunDisplayAction(DisplayAction.Preview);
    private async void DisplayRestoreClick(object sender, RoutedEventArgs args) => await RunDisplayAction(DisplayAction.Restore);
    private async void DisplayUndoClick(object sender, RoutedEventArgs args) => await RunDisplayAction(DisplayAction.Undo);
    private void DisplayStopClick(object sender, RoutedEventArgs args) => _restore?.Cancel();

    internal async Task<bool> RunDisplayAction(DisplayAction action, DisplayArrangement? stable = null,
        Action<WindowLayoutMatch, WindowInfo>? onVerified = null) {
        if (_lifetime.IsCancellationRequested || _settingsFailed) { return false; }
        if (_busy || _settling) {
            DisplaySummary.Text = "Wait for the display configuration or active operation to finish.";
            return false;
        }
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(_lifetime.Token);
        _restore = cancel;
        SetBusy(true);
        var elapsed = Stopwatch.StartNew();
        var report = new List<string>();
        int verified = 0;
        bool automatic = action == DisplayAction.Automatic;
        bool undo = action == DisplayAction.Undo;
        try {
            PlacementDetails.Visibility = Visibility.Collapsed;
            PlacementDetails.IsExpanded = false;
            DisplayResults.Text = "";
            if (!automatic) { WorkspaceScroll.ChangeView(null, 0, null); }
            var arrangement = stable ?? DisplayArrangement.Read();
            DisplayRecoverySession.RequireUnlocked();
            if (action == DisplayAction.Remember) {
                string? remaining = (RemainingDisplay.SelectedItem as ComboBoxItem)?.Tag as string;
                int count = _session.Remember(arrangement, remaining);
                int displays = arrangement.Displays.Count;
                DisplaySummary.Text = $"Remembered {count} {(count == 1 ? "window" : "windows")} on {displays} {(displays == 1 ? "display" : "displays")}." +
                    (!arrangement.Reliable ? " Identity or mode uncertain. Restore manually." :
                        _settings.RestoreOnReconnect ? " Automatic recovery enabled." : " Manual recovery enabled.");
                DisplayResults.Text = DescribeTaskbars();
                return true;
            }
            var steps = undo ? _session.UndoPlan(arrangement.Key).Select(m => new DisplayRecoveryStep(m, true, "Undo")).ToArray()
                : _session.Preview(arrangement, automatic);
            if (action is DisplayAction.BackToWork or DisplayAction.Automatic) {
                steps = steps.Select(step => step.Move && !Recipe.For(step.Match.SavedWindow.ProcessName).RestoreWindows
                    ? step with { Move = false, Reason = "Keep current position" } : step).ToArray();
            }
            var moves = steps.Where(s => s.Move).ToArray();
            var positions = new List<string>();
            foreach (var step in steps) {
                var saved = step.Match.SavedWindow;
                var live = step.Match.Window;
                string from = live == null ? "" : $"{DescribeWindow(live)} → ";
                positions.Add($"{saved.Title} · {from}{DescribeWindow(saved)}");
                var display = arrangement.Displays.FirstOrDefault(d => d.Contains(saved));
                string destination = display == null ? "its saved position" : $"display {display.Number}";
                report.Add(step.Move ? $"Move “{saved.Title}” back to {destination}." : $"{step.Reason} · {saved.Title}");
            }
            PositionReport.Text = string.Join("\n", positions);
            PlacementDetails.Visibility = positions.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
            DisplaySummary.Text = $"{moves.Length} to move · {steps.Count - moves.Length} unchanged or skipped";
            if (action == DisplayAction.Preview) { return true; }
            bool allMatched = steps.Count > 0 && steps.All(s => s.Move || s.Reason == "Already correct");
            bool backToWork = action == DisplayAction.BackToWork;
            AppChoice[] launches = [];
            if (backToWork) {
                var selected = await ReviewWorkspace(arrangement, steps, report, cancel.Token);
                if (selected == null) { return false; }
                launches = selected;
                DisplayRecoverySession.Verify(arrangement.Key);
                elapsed.Restart();
            } else if (moves.Length == 0) {
                return allMatched;
            } else if (!automatic) {
                var dialog = new ContentDialog {
                    XamlRoot = XamlRoot, RequestedTheme = ActualTheme, Title = undo ? "Undo the last restore?" : moves.Length == 1 ? "Move this window?" : $"Move {moves.Length} windows?",
                    Content = new ScrollViewer { MaxHeight = 280, Content = new TextBlock { TextWrapping = TextWrapping.Wrap,
                        Text = (arrangement.Reliable ? "" : "Confirm these are the same physical displays.\n") + string.Join("\n", report) } },
                    PrimaryButtonText = undo ? "Undo" : "Restore", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close
                };
                if (await dialog.ShowAsync() != ContentDialogResult.Primary) { return false; }
                elapsed.Restart();
            }
            cancel.Token.ThrowIfCancellationRequested();
            if (!undo && moves.Length > 0) {
                _session.BeginRestore(arrangement.Key);
            }
            report.Clear();
            report.AddRange(steps.Where(s => !s.Move && !launches.Any(c => c.Position == s.Match.SavedWindow)).Select(s => $"{s.Reason} · {s.Match.SavedWindow.Title}"));
            int launchStart = report.Count;
            report.AddRange(launches.Select(choice => $"{choice.App.Name} · Not attempted"));
            foreach (var step in moves) {
                await Task.Delay(20, cancel.Token);
                cancel.Token.ThrowIfCancellationRequested();
                string result = _session.Apply(arrangement.Key, step.Match, undo, automatic ? _inputAtHint : null, cancel.Token, onVerified);
                report.Add($"{result} · {step.Match.SavedWindow.Title}");
                if (result == "Verified") { verified++; }
                DisplaySummary.Text = $"Verified {verified} of {moves.Length} moves…";
            }
            if (backToWork) {
                int placed = verified == moves.Length ? await OpenMissingApps(arrangement.Key, launches, report, launchStart, cancel.Token) : 0;
                string moveSummary = moves.Length == 0 ? "" : $"{verified} of {moves.Length} moves verified";
                string launchSummary = launches.Length == 0 ? "" : $"{placed} of {launches.Length} apps opened and placed";
                DisplaySummary.Text = string.Join(" · ", new[] { moveSummary, launchSummary }.Where(s => s.Length > 0));
                if (verified != moves.Length && launches.Length > 0) { report.Add("A move failed verification. No apps were opened."); }
                return verified == moves.Length && placed == launches.Length;
            }
            DisplaySummary.Text = $"{verified} of {moves.Length} moves verified · {steps.Count - moves.Length} skipped · {elapsed.ElapsedMilliseconds} ms";
            return allMatched && verified == moves.Length;
        } catch (OperationCanceledException) {
            DisplaySummary.Text = $"Stopped after {verified} verified moves. Remembered layout preserved.";
        } catch (Exception ex) {
            DisplaySummary.Text = $"{verified} verified. {ex.Message}";
        } finally {
            if (action != DisplayAction.Remember) {
                DisplayResults.Text = string.Join("\n", report) + "\n" + DescribeTaskbars();
            }
            _restore = null;
            SetBusy(false);
        }
        return false;
    }

    private static string DescribeWindow(WindowPosition w) =>
        $"{w.State} {w.Width} × {w.Height} at ({w.Left}, {w.Top})";

    private static string DescribeTaskbars() {
        try {
            var tiles = DisplayTile.Read(new Monitors());
            var bars = new TaskbarService().GetTaskbars();
            if (bars.Count == 0 || !tiles.Any(t => bars.Any(b => b.MonitorIndex == t.Item.Monitor.Index))) {
                return "Windows taskbar details are unavailable.";
            }
            var labels = tiles.Select(t => {
                var bar = bars.FirstOrDefault(b => b.MonitorIndex == t.Item.Monitor.Index);
                string location = bar == null ? "unknown" : bar.IsVisible ? bar.Position.ToString() : "hidden";
                return $"{t.Number}{(t.Item.Monitor.IsPrimary ? " (primary)" : "")} · {location}";
            });
            return "Taskbars   " + string.Join("   ", labels) + "\nFor misplaced app buttons, choose Check taskbar in the tray.";
        } catch (Exception) { return "Taskbar details unavailable."; }
    }
}
