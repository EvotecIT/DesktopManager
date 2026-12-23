using DesktopManager.App.Core;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace DesktopManager.App;

public sealed partial class MainWindow {
    private WindowEventWatcher? _openWatcher;
    private WindowOpenRuleRunner? _openRunner;
    // The watcher reads this copy on its own threads while the profile can change in the window.
    private volatile IReadOnlyList<WindowLayoutProfileDefinition> _openRules = [];
    private volatile bool _launchingApp;

    internal IReadOnlyList<WindowRuleOption> RuleOptions => (_profile.Layouts ?? []).Where(layout => layout?.Rules != null)
        .SelectMany(layout => layout.Rules.Where(rule => rule != null).Select(rule => new WindowRuleOption(layout, rule, _displays, _profile, _layoutRuleExecutor.LastRun(layout.Id, rule.Id))))
        .ToArray();

    internal IReadOnlyList<WindowRuleObservation> OpenWindows() {
        try {
            return _layoutRuleExecutor.OpenWindows();
        } catch (Exception ex) {
            AddLog($"Could not list open windows. {ex.Message}", true);
            return [];
        }
    }

    internal void ApplyRulesNow() => ApplyLayoutRules(addDetailsToLog: true);

    internal async Task PreviewRules() {
        IReadOnlyList<(WindowRuleDefinition Rule, WindowRuleObservation Window)> matches;
        try {
            matches = _layoutRuleExecutor.Preview(_profile.Layouts);
        } catch (Exception ex) {
            AddLog($"Could not preview the rules. {ex.Message}", true);
            return;
        }
        var rows = new StackPanel { Spacing = 12 };
        foreach (var (rule, window) in matches) {
            rows.Children.Add(new StackPanel { Children = {
                new TextBlock { Text = window.Title, FontWeight = Microsoft.UI.Text.FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = $"{rule.Name}: {ActionText.Describe(rule.Action, _displays)}", TextWrapping = TextWrapping.Wrap, Opacity = 0.75 }
            } });
        }
        if (matches.Count == 0) {
            rows.Children.Add(new TextBlock { Text = "No open window matches an enabled rule.", TextWrapping = TextWrapping.Wrap });
        }
        if (await Confirm(matches.Count == 0 ? "No matches" : $"{matches.Count} matching windows",
            new ScrollViewer { MaxHeight = 380, Content = rows }, matches.Count == 0 ? null : "Apply now")) {
            ApplyRulesNow();
        }
    }

    private void UpdateOpenRules() {
        bool wanted = string.IsNullOrWhiteSpace(_profileLoadError) && _profile.WindowOpenRulesEnabled &&
            HotkeyProfileValidator.Validate(_profile).IsValid &&
            _profile.Layouts.Any(layout => layout.Enabled && layout.Rules.Any(rule => rule.Enabled && rule.RunWhenOpened));
        if (!wanted) {
            StopOpenRules();
            return;
        }
        _openRules = HotkeyProfileStore.Clone(_profile).Layouts;
        if (_openWatcher != null) {
            return;
        }
        try {
            var existing = new WindowManager().GetWindows(new WindowQueryOptions {
                IncludeHidden = false, IncludeCloaked = true, IncludeOwned = true, IncludeEmptyTitles = true
            }).Select(window => window.Handle);
            var runner = new WindowOpenRuleRunner(existing, ObserveNewWindow,
                window => WindowRuleEvaluator.Evaluate(_openRules, window, openedOnly: true), PlaceNewWindow,
                () => WorkspacePanel.IsPlacingWindows || _benchmarkRun != null || _launchingApp, () => WorkspacePanel.DisplaysChanging,
                TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(100));
            _openRunner = runner;
            _openWatcher = new WindowEventWatcher(WindowEventKinds.Shown | WindowEventKinds.Destroyed, skipOwnProcess: true);
            _openWatcher.WindowChanged += (_, change) => {
                if (change.Kind == WindowEventKinds.Destroyed) {
                    runner.WindowDestroyed(change.Handle);
                } else if (WindowManager.GetRootWindowHandle(change.Handle) == change.Handle) {
                    runner.WindowShown(change.Handle);
                }
            };
        } catch (Exception ex) {
            StopOpenRules();
            AddLog($"Rules for new windows could not start. {ex.Message}", true);
        }
    }

    private WindowRuleObservation? ObserveNewWindow(IntPtr handle) {
        try {
            return _layoutRuleExecutor.ObserveNew(handle);
        } catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or System.ComponentModel.Win32Exception) {
            // The window can close while it is being read.
            return null;
        }
    }

    private void PlaceNewWindow(WindowRuleEvaluation evaluation, WindowRuleObservation window, Func<bool> isCurrent) {
        // Rules can change while this window waits for another placement, so use the ones that are saved when its turn comes.
        WindowRuleEvaluation? Latest() {
            var latest = WindowRuleEvaluator.Evaluate(_openRules, window, openedOnly: true);
            return latest.Matched && isCurrent() ? latest : null;
        }
        if (_layoutRuleExecutor.Place(evaluation, window, Latest, out bool applied) is not { } message) {
            return;
        }
        DispatcherQueue.TryEnqueue(() => {
            if (!_exitRequested) {
                AddLog(message, !applied);
                RulesView.Refresh();
            }
        });
    }

    private void StopOpenRules() {
        _openRunner?.Dispose();
        _openRunner = null;
        try {
            _openWatcher?.Dispose();
        } catch (TimeoutException ex) {
            AddLog(ex.Message, true);
        }
        _openWatcher = null;
    }
}
