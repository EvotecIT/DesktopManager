using DesktopManager.App.Core;

namespace DesktopManager.App;

internal sealed class WindowRuleOption {
    public WindowRuleOption(WindowLayoutProfileDefinition layout, WindowRuleDefinition rule, IReadOnlyList<DisplayTile> displays,
        HotkeyProfile profile, DateTimeOffset? lastRun) {
        Key = (layout.Id, rule.Id);
        LayoutEnabled = layout.Enabled;
        IsEnabled = rule.Enabled;
        Name = rule.Name ?? "";
        var conditions = new List<string>();
        void Describe(string label, string? pattern) {
            if (!string.IsNullOrWhiteSpace(pattern) && pattern != "*") {
                string inner = pattern.Trim('*');
                bool contains = pattern == $"*{inner}*" && inner.IndexOfAny(['*', '?']) < 0;
                string relation = contains ? "contains" : pattern.IndexOfAny(['*', '?']) >= 0 ? "matches" : "is";
                conditions.Add($"{label} {relation} {(contains ? inner : pattern)}");
            }
        }
        Describe("app", rule.Match?.ProcessNamePattern);
        Describe("title", rule.Match?.TitlePattern);
        Describe("path", rule.Match?.ProcessPathPattern);
        string condition = conditions.Count == 0 ? "No app chosen" : "When " + string.Join(" and ", conditions);
        Summary = $"{condition} → {ActionText.Describe(rule.Action, displays)}";
        Trigger = !layout.Enabled ? "Layout is off"
            : (rule.RunWhenOpened, profile.WindowOpenRulesEnabled, profile.ApplyRulesOnStartup) switch {
                (true, true, true) => "When it opens, at startup",
                (true, true, false) => "When it opens",
                (true, false, true) => "At startup (opening paused)",
                (true, false, false) => "When it opens (paused)",
                (false, _, true) => "At startup",
                _ => "Manual"
            };
        LastRun = lastRun is { } time ? $"Last run {time:t}" : "Not run yet";
        LastRunDetails = lastRun?.ToString("G") ?? "This rule has not moved a window since DesktopManager started.";
    }

    public (string Layout, string Rule) Key { get; }
    public bool IsEnabled { get; }
    public string Name { get; }
    public string Summary { get; }
    public string Trigger { get; }
    public string LastRun { get; }
    public string LastRunDetails { get; }
    public bool LayoutEnabled { get; }
}
