#if NET10_0_OR_GREATER && WINDOWS
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace DesktopManager;

/// <summary>One catalog app can open once, even when the layout contains several windows for it.</summary>
internal sealed record WorkspaceAppRecovery(string Key, IReadOnlyList<WindowPosition> Positions) {
    internal static string? CatalogKey(string? processName) => processName?.ToLowerInvariant() switch {
        "notepad" => "notepad",
        "calculator" or "calculatorapp" or "calc" => "calculator",
        "mspaint" or "paint" => "paint",
        "charmap" => "charmap",
        "msedge" => "edge",
        "chrome" => "chrome",
        "firefox" => "firefox",
        "code" => "vscode",
        "devenv" => "visualstudio",
        _ => null
    };

    internal static IReadOnlyList<WorkspaceAppRecovery> Candidates(IReadOnlyList<DisplayRecoveryStep> steps, DisplayArrangement layout,
        WorkspaceCatalog? catalog = null, WorkspaceRecipe? recipe = null) {
        catalog ??= WorkspaceCatalog.Empty;
        var result = new List<WorkspaceAppRecovery>();
        foreach (var group in steps.GroupBy(step => catalog.KeyFor(step.Match.SavedWindow.ProcessName))) {
            if (group.Key == null || group.Any(step => step.Match.Status != WindowLayoutMatchStatus.Missing)) { continue; }
            var slots = group.Select(step => step.Match.SavedWindow).Where(window =>
                recipe?.For(window.ProcessName).Missing != MissingAppPolicy.LeaveClosed &&
                !string.IsNullOrWhiteSpace(window.ClassName) && window.ClassName != "#32770" &&
                layout.Displays.Count(display => display.Contains(window)) == 1).ToArray();
            if (slots.Length > 0) { result.Add(new(group.Key, slots)); }
        }
        return result;
    }

    // A changed title, a hidden window, or a background instance is not permission to launch another copy.
    internal static HashSet<string> Running(WorkspaceCatalog? catalog = null) {
        catalog ??= WorkspaceCatalog.Empty;
        using var current = Process.GetCurrentProcess();
        int session = current.SessionId;
        var running = new HashSet<string>();
        var processes = Process.GetProcesses();
        try {
            foreach (var process in processes) {
                try {
                    if (catalog.KeyFor(process.ProcessName) is { } key && process.SessionId == session) {
                        running.Add(key);
                    }
                } catch (InvalidOperationException) when (process.HasExited) {
                    // Exited between enumeration and lookup.
                }
            }
        } finally {
            foreach (var process in processes) { process.Dispose(); }
        }
        return running;
    }

    internal static bool MatchesLaunch(WindowPosition saved, WindowPosition opened, int startedPid, WorkspaceCatalog? catalog = null) =>
        startedPid > 0 && opened.ProcessId == startedPid && opened.Handle != IntPtr.Zero &&
        (catalog ?? WorkspaceCatalog.Empty).KeyFor(saved.ProcessName) is { } key &&
        (catalog ?? WorkspaceCatalog.Empty).KeyFor(opened.ProcessName) == key &&
        saved.ClassName == opened.ClassName && WindowApplicationIdentity.Matches(saved.AppUserModelId, opened.AppUserModelId);
}
#endif
