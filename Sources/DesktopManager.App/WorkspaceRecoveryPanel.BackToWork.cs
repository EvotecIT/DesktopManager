using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DesktopManager.App;

public sealed partial class WorkspaceRecoveryPanel {
    private sealed record AppChoice(WorkflowApplication App, WindowPosition Position);

    private async void BackToWorkClick(object sender, RoutedEventArgs args) =>
        await RunDisplayAction(DisplayAction.BackToWork);

    private async Task<AppChoice[]?> ReviewWorkspace(DisplayArrangement layout, IReadOnlyList<DisplayRecoveryStep> steps,
        List<string> report, CancellationToken token) {
        var candidates = WorkspaceAppRecovery.Candidates(steps, layout, _catalog, Recipe);
        var running = candidates.Count == 0 ? [] : WorkspaceAppRecovery.Running(_catalog);
        int moves = steps.Count(step => step.Move);
        var body = new StackPanel { Spacing = 10 };
        var choices = new List<ComboBox>();
        var dialog = new ContentDialog {
            XamlRoot = XamlRoot, RequestedTheme = ActualTheme, Title = Recipe.ActionName,
            Content = new ScrollViewer { MaxHeight = 390, Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled },
            CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.None
        };
        TextBlock Text(string text) => new() { Text = text, TextWrapping = TextWrapping.Wrap, IsTextSelectionEnabled = true };
        void Heading(string text) {
            var heading = Text(text);
            heading.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
            body.Children.Add(heading);
        }
        void Update() {
            int launches = choices.Count(box => box.SelectedIndex > 0);
            dialog.IsPrimaryButtonEnabled = moves + launches > 0;
            dialog.PrimaryButtonText = launches == 0 ? "Restore windows" : moves == 0 ? "Open selected apps" : "Restore and open";
        }
        var summary = Text("");
        summary.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
        body.Children.Add(Text($"Profile · {Recipe.Name}"));
        body.Children.Add(summary);
        if (!layout.Reliable) { body.Children.Add(Text("Check that these are the same physical displays before continuing.")); }
        for (int i = 0; i < steps.Count; i++) {
            if (steps[i].Move) { body.Children.Add(Text(report[i])); }
        }

        var skipped = new List<string>();
        var offered = new HashSet<WindowPosition>();
        foreach (var group in candidates) {
            var app = WorkflowApplication.Resolve(group.Key);
            if (running.Contains(group.Key) || app.Executable == null) {
                skipped.Add(running.Contains(group.Key) ? $"{app.Name} is already running." : $"{app.Name} installation not found.");
                foreach (var position in group.Positions) { offered.Add(position); }
                continue;
            }
            if (choices.Count == 0) {
                Heading("Missing apps");
                body.Children.Add(Text("Choose one position per app. Apps open without file arguments.\nIf verification fails, later apps stay closed."));
                body.Children.Add(Text("Undo moves existing windows back and leaves new apps open."));
            }
            var box = new ComboBox { Header = app.Name, HorizontalAlignment = HorizontalAlignment.Stretch };
            box.Items.Add(new ComboBoxItem { Content = "Leave closed" });
            foreach (var saved in group.Positions) {
                offered.Add(saved);
                var display = layout.Displays.Single(d => d.Contains(saved));
                string label = $"Display {display.Number} · {saved.State} · {saved.Width} × {saved.Height}";
                if (group.Positions.Count > 1) {
                    label += $" at ({saved.Left}, {saved.Top})";
                }
                if (!string.Equals(saved.Title, app.Name, StringComparison.OrdinalIgnoreCase)) {
                    label += $" · {saved.Title}";
                }
                var item = new ComboBoxItem { Content = label, Tag = new AppChoice(app, saved) };
                ToolTipService.SetToolTip(item, $"Display {display.Number} · {DescribeWindow(saved)} · {saved.Title}");
                box.Items.Add(item);
            }
            box.SelectedIndex = group.Positions.Count == 1 &&
                Recipe.For(group.Positions[0].ProcessName).Missing == MissingAppPolicy.Select ? 1 : 0;
            choices.Add(box);
            box.SelectionChanged += (_, _) => Update();
            body.Children.Add(box);
            var path = Text(app.Executable);
            path.FontSize = 12;
            body.Children.Add(path);
        }
        foreach (var step in steps.Where(s => !s.Move && s.Reason != "Already correct" && !offered.Contains(s.Match.SavedWindow))) {
            string reason = step.Match.Status != WindowLayoutMatchStatus.Missing ? step.Reason :
                Recipe.For(step.Match.SavedWindow.ProcessName).Missing == MissingAppPolicy.LeaveClosed ? "Leave closed" : "No supported launch";
            skipped.Add($"{step.Match.SavedWindow.Title} · {reason}");
        }
        int inPlace = steps.Count(s => s.Reason == "Already correct");
        var counts = new List<string> { layout.Displays.Count == 1 ? "1 connected display" : $"{layout.Displays.Count} connected displays" };
        if (moves > 0) { counts.Add($"{moves} to move"); }
        if (inPlace > 0) { counts.Add($"{inPlace} in place"); }
        if (choices.Count > 0) { counts.Add(choices.Count == 1 ? "1 missing app" : $"{choices.Count} missing apps"); }
        summary.Text = string.Join(" · ", counts);
        if (skipped.Count > 0) {
            Heading("Skipped");
            body.Children.Add(Text(string.Join("\n", skipped)));
        }
        if (moves == 0 && choices.Count == 0) {
            dialog.CloseButtonText = "Close";
            body.Children.Add(Text(skipped.Count == 0 ? "Your windows are already in place." : "No actions available for this layout."));
        } else {
            Update();
        }
        token.ThrowIfCancellationRequested();
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) { return null; }
        token.ThrowIfCancellationRequested();
        return choices.Select(box => (box.SelectedItem as ComboBoxItem)?.Tag).OfType<AppChoice>().ToArray();
    }

    private async Task<int> OpenMissingApps(string key, AppChoice[] choices, List<string> report, int entry, CancellationToken token) {
        int placed = 0;
        for (int i = 0; i < choices.Length; i++, entry++) {
            var choice = choices[i];
            token.ThrowIfCancellationRequested();
            var app = choice.App;
            DisplayRecoverySession.Verify(key);
            if (WorkspaceAppRecovery.Running(_catalog).Contains(app.Key)) {
                report[entry] = $"{app.Name} started during review. Skipped.";
                continue;
            }
            DisplaySummary.Text = $"Opening {app.Name}…";
            report[entry] = $"Could not start {app.Name}.";
            using var child = app.Start();
            report[entry] = $"{app.Name} started. Placement unverified. Check the app before retrying.";
            var elapsed = System.Diagnostics.Stopwatch.StartNew();
            var window = await WorkflowApplication.WaitForWindow(child, token);
            token.ThrowIfCancellationRequested();
            if (window == null || child.HasExited) { break; }
            DisplayRecoverySession.Verify(key);
            // Refresh eligibility after sampling the displays. A splash window can
            // disappear or gain a companion while Windows reports its topology.
            WindowInfo? current;
            try {
                current = await WorkflowApplication.SingleWindowAsync(child.Id, elapsed, token);
            } catch (TimeoutException) {
                break;
            }
            token.ThrowIfCancellationRequested();
            DisplayRecoverySession.RequireUnlocked();
            if (child.HasExited || elapsed.ElapsedMilliseconds >= 10000) { break; }
            var manager = new WindowManager();
            if (current == null || current.Handle != window.Handle || current.ThreadId != window.ThreadId ||
                current.Title != window.Title || !DisplayRecoverySession.EligibleTarget(current)) { break; }
            var live = manager.GetWindowPosition(current);
            live.ThreadId = current.ThreadId;
            if (child.HasExited || !WorkspaceAppRecovery.MatchesLaunch(choice.Position, live, child.Id, _catalog)) { break; }
            var match = new WindowLayoutMatch(choice.Position, live, WindowLayoutMatchStatus.Matched, 1);
            token.ThrowIfCancellationRequested();
            var result = new WorkspaceWindowApi().Apply(match);
            if (!result.Applied) { break; }
            placed++;
            report[entry] = $"Opened and placed {app.Name}.";
        }
        return placed;
    }
}
