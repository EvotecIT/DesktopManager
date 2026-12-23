namespace DesktopManager.App.Core;

/// <summary>
/// Small helpers for profile editing operations shared by app UI and tests.
/// </summary>
public static class HotkeyProfileEditor {
    /// <summary>
    /// Creates a disabled custom window action ready for user editing.
    /// </summary>
    /// <param name="existingFunctions">Existing functions used to select a unique id.</param>
    /// <returns>A new window-management function.</returns>
    public static HotkeyFunctionDefinition CreateCustomWindowAction(IEnumerable<HotkeyFunctionDefinition>? existingFunctions) {
        string id = CreateUniqueId("custom-window-action", existingFunctions?.Where(function => function != null).Select(function => function.Id));
        return new HotkeyFunctionDefinition {
            Id = id,
            Name = "New hotkey",
            Category = "Custom Functions",
            Enabled = false,
            Hotkey = string.Empty,
            ActionType = HotkeyActionKinds.ManageWindow,
            WindowAction = new WindowHotkeyActionDefinition {
                Target = WindowTargets.ActiveWindow,
                Monitor = MonitorTargets.Current,
                Placement = WindowPlacements.Maximize,
                VerifyAfterAction = true
            }
        };
    }

    /// <summary>
    /// Creates a window rule ready for user editing. It starts disabled so that it cannot move windows before it is saved.
    /// </summary>
    /// <param name="existingRules">Existing rules used to select a unique id.</param>
    /// <returns>A new window rule.</returns>
    public static WindowRuleDefinition CreateWindowRule(IEnumerable<WindowRuleDefinition>? existingRules) {
        return new WindowRuleDefinition {
            Id = CreateUniqueId("window-rule", existingRules?.Where(rule => rule != null).Select(rule => rule.Id)),
            Name = "New rule",
            Enabled = false,
            RunWhenOpened = true
        };
    }

    /// <summary>
    /// Normalizes a process pattern. Windows shows names with an extension, while rules match the name without it.
    /// </summary>
    /// <param name="value">User-entered process name.</param>
    /// <returns>A usable wildcard pattern.</returns>
    public static string NormalizeProcessPattern(string? value) {
        string pattern = NormalizePattern(value);
        return pattern.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && pattern.Length > 4 ? pattern[..^4] : pattern;
    }

    /// <summary>
    /// Builds a title pattern that matches the entered text anywhere, unless it already contains wildcards.
    /// </summary>
    /// <param name="value">User-entered title text.</param>
    /// <returns>A usable wildcard pattern.</returns>
    public static string NormalizeTitlePattern(string? value) {
        string pattern = NormalizePattern(value);
        return pattern.IndexOfAny(['*', '?']) >= 0 ? pattern : $"*{pattern}*";
    }

    /// <summary>
    /// Determines whether a rule names a window, rather than matching every window on the desktop.
    /// </summary>
    /// <param name="match">Rule match criteria.</param>
    /// <returns><c>true</c> when at least one pattern narrows the match.</returns>
    public static bool HasCondition(WindowRuleMatchDefinition match) {
        return new[] { match.TitlePattern, match.ProcessNamePattern, match.ProcessPathPattern }
            .Any(pattern => !string.IsNullOrWhiteSpace(pattern) && pattern.Trim().Trim('*').Length > 0);
    }

    /// <summary>
    /// Clones a window action so profile functions and rules do not share mutable references.
    /// </summary>
    /// <param name="action">Action to clone.</param>
    /// <returns>A copy of the action.</returns>
    public static WindowHotkeyActionDefinition CloneWindowAction(WindowHotkeyActionDefinition action) {
        if (action == null) {
            throw new ArgumentNullException(nameof(action));
        }

        return new WindowHotkeyActionDefinition {
            Target = action.Target,
            Monitor = action.Monitor,
            MonitorIndex = action.MonitorIndex,
            MonitorStableKey = action.MonitorStableKey,
            Placement = action.Placement,
            ExactLeft = action.ExactLeft,
            ExactTop = action.ExactTop,
            ExactWidth = action.ExactWidth,
            ExactHeight = action.ExactHeight,
            VerifyAfterAction = action.VerifyAfterAction
        };
    }

    /// <summary>
    /// Normalizes empty wildcard patterns to match all values.
    /// </summary>
    /// <param name="value">User-entered pattern.</param>
    /// <returns>A usable wildcard pattern.</returns>
    public static string NormalizePattern(string? value) {
        return string.IsNullOrWhiteSpace(value) ? "*" : value.Trim();
    }

    private static string CreateUniqueId(string baseId, IEnumerable<string>? existingIds) {
        HashSet<string> existing = existingIds == null
            ? new HashSet<string>(StringComparer.OrdinalIgnoreCase)
            : new HashSet<string>(existingIds.Where(id => !string.IsNullOrWhiteSpace(id)), StringComparer.OrdinalIgnoreCase);

        string normalized = NormalizeId(baseId, "item");
        if (!existing.Contains(normalized)) {
            return normalized;
        }

        int suffix = 2;
        while (existing.Contains($"{normalized}-{suffix}")) {
            suffix++;
        }

        return $"{normalized}-{suffix}";
    }

    private static string NormalizeId(string? value, string fallback) {
        string source = string.IsNullOrWhiteSpace(value) ? fallback : value;
        string normalized = new string(source!
            .ToLowerInvariant()
            .Select(character => char.IsLetterOrDigit(character) ? character : '-')
            .ToArray()).Trim('-');

        return string.IsNullOrWhiteSpace(normalized) ? fallback : normalized;
    }
}
