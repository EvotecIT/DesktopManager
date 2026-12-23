using System.Collections.Concurrent;
using DesktopManager.App.Core;

namespace DesktopManager.App;

internal sealed class WindowLayoutRuleExecutor {
    private readonly global::DesktopManager.WindowManager _windowManager;
    private readonly global::DesktopManager.WindowPlacementService _placementService;

    // Rules run from the window and from the thread that watches for new windows.
    private readonly ConcurrentDictionary<(string Layout, string Rule), DateTimeOffset> _lastRuns = new();
    private readonly object _placing = new();

    internal DateTimeOffset? LastRun(string layout, string rule) =>
        _lastRuns.TryGetValue((layout, rule), out var time) ? time : null;

    public WindowLayoutRuleExecutor()
        : this(new global::DesktopManager.WindowManager(), new global::DesktopManager.WindowPlacementService()) {
    }

    private WindowLayoutRuleExecutor(
        global::DesktopManager.WindowManager windowManager,
        global::DesktopManager.WindowPlacementService placementService) {
        _windowManager = windowManager;
        _placementService = placementService;
    }

    public WindowLayoutRuleExecutionResult ApplyRules(IEnumerable<WindowLayoutProfileDefinition>? layouts) {
        WindowLayoutRuleExecutionResult result = new();
        if (layouts == null || !layouts.Any(layout => layout.Enabled && layout.Rules != null && layout.Rules.Any(rule => rule.Enabled))) {
            result.Messages.Add("No enabled layout rules are configured.");
            return result;
        }

        IReadOnlyList<global::DesktopManager.WindowInfo> windows = GetVisibleWindows();
        result.WindowsScanned = windows.Count;

        foreach (global::DesktopManager.WindowInfo window in windows) {
            WindowRuleObservation observation = CreateObservation(window);
            WindowRuleEvaluation evaluation = WindowRuleEvaluator.Evaluate(layouts, observation);
            if (!evaluation.Matched) {
                continue;
            }

            result.Matches++;
            string message = Place(evaluation, observation, null, out bool applied)!;
            result.Messages.Add(message);
            if (applied) {
                result.Applied++;
            } else {
                result.Failed++;
            }
        }

        if (result.Matches == 0) {
            result.Messages.Add("No visible windows matched enabled layout rules.");
        }

        return result;
    }

    /// <summary>Lists what the enabled rules would do now, without moving anything.</summary>
    internal IReadOnlyList<(WindowRuleDefinition Rule, WindowRuleObservation Window)> Preview(IEnumerable<WindowLayoutProfileDefinition>? layouts) {
        var matches = new List<(WindowRuleDefinition, WindowRuleObservation)>();
        foreach (global::DesktopManager.WindowInfo window in GetVisibleWindows()) {
            WindowRuleObservation observation = CreateObservation(window);
            if (WindowRuleEvaluator.Evaluate(layouts, observation).Rule is { } rule) {
                matches.Add((rule, observation));
            }
        }
        return matches;
    }

    /// <summary>Lists open app windows that a rule can match.</summary>
    internal IReadOnlyList<WindowRuleObservation> OpenWindows() =>
        GetVisibleWindows().Where(window => window.ProcessId != Environment.ProcessId).Select(CreateObservation).ToArray();

    /// <summary>
    /// Applies one matching rule. Another placement can keep it waiting, so <paramref name="refresh"/> reads the match again
    /// when its turn comes. Returns null without moving anything when there is no match any more.
    /// </summary>
    internal string? Place(WindowRuleEvaluation evaluation, WindowRuleObservation window, Func<WindowRuleEvaluation?>? refresh, out bool applied) {
        applied = false;
        lock (_placing) {
            if (refresh != null) {
                if (refresh() is not { } latest) {
                    return null;
                }
                evaluation = latest;
            }
            string rule = evaluation.Rule!.Name;
            _lastRuns[(evaluation.Layout!.Id, evaluation.Rule!.Id)] = DateTimeOffset.Now;
            try {
                applied = _placementService.Apply(evaluation.Request!).Verified;
                return applied ? $"Rule “{rule}” placed “{window.Title}”."
                    : $"Rule “{rule}” moved “{window.Title}”, but the app did not keep that position.";
            } catch (Exception ex) {
                return $"Rule “{rule}” could not place “{window.Title}”. {ex.Message}";
            }
        }
    }

    /// <summary>Reads a new window, or returns null while a rule should not touch it.</summary>
    internal WindowRuleObservation? ObserveNew(IntPtr handle) {
        global::DesktopManager.WindowInfo? window = _windowManager.GetWindow(handle, includeHidden: false, includeCloaked: false,
            includeOwned: false, includeEmptyTitles: false);
        // Splash screens and message boxes cannot be resized. An app that starts minimized should stay minimized.
        const long resizable = 0x00040000;
        return window == null || window.State == global::DesktopManager.WindowState.Minimize ||
            (global::DesktopManager.MonitorNativeMethods.GetWindowLongPtr(handle, -16).ToInt64() & resizable) == 0 ||
            !global::DesktopManager.DisplayRecoverySession.EligibleTarget(window) ? null : CreateObservation(window);
    }

    private IReadOnlyList<global::DesktopManager.WindowInfo> GetVisibleWindows() {
        return _windowManager.GetWindows(new global::DesktopManager.WindowQueryOptions {
            IncludeHidden = false,
            IncludeCloaked = false,
            IncludeOwned = false,
            IncludeEmptyTitles = false,
            IsVisible = true
        });
    }

    private WindowRuleObservation CreateObservation(global::DesktopManager.WindowInfo window) {
        global::DesktopManager.WindowProcessInfo process = _windowManager.GetWindowProcessInfo(window);
        return new WindowRuleObservation {
            Handle = window.Handle,
            Title = window.Title,
            ProcessName = process.ProcessName,
            ProcessPath = process.ProcessPath ?? string.Empty
        };
    }
}
