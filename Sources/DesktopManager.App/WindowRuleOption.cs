using DesktopManager.App.Core;

namespace DesktopManager.App;

internal sealed class WindowRuleOption {
    public WindowRuleOption(WindowLayoutProfileDefinition layout, WindowRuleDefinition rule, IEnumerable<DisplayTile> monitors) {
        LayoutId = layout.Id;
        RuleId = rule.Id;
        DisplayName = $"{layout.Name}: {rule.Name}";
        string titlePattern = rule.Match?.TitlePattern ?? "<missing title match>";
        string processPattern = rule.Match?.ProcessNamePattern ?? "<missing process match>";
        string placement = rule.Action?.Placement ?? "<missing action>";
        Details = $"{(rule.Enabled ? "Enabled" : "Disabled")} | {titlePattern} | {processPattern} | {placement}";
        IsEnabled = rule.Enabled;
        Name = rule.Name;
        var conditions = new[] { processPattern, titlePattern, rule.Match?.ProcessPathPattern }
            .Where(pattern => !string.IsNullOrWhiteSpace(pattern) && pattern != "*");
        Condition = string.Join(" • ", conditions.DefaultIfEmpty("All windows"));
        Placement = DescribePlacement(rule.Action, monitors, placement);
        LayoutEnabled = layout.Enabled;
    }

    private static string DescribePlacement(WindowHotkeyActionDefinition? action, IEnumerable<DisplayTile> monitors, string placement) {
        if (action == null || string.Equals(placement, WindowPlacements.Restore, StringComparison.OrdinalIgnoreCase)) {
            return placement;
        }
        if (string.Equals(placement, WindowPlacements.ExactRectangle, StringComparison.OrdinalIgnoreCase)) {
            return $"{action.ExactLeft}, {action.ExactTop} • {action.ExactWidth} × {action.ExactHeight}";
        }
        var stable = string.IsNullOrWhiteSpace(action.MonitorStableKey) ? null : monitors.FirstOrDefault(m =>
            string.Equals(m.Item.Identity.StableKey, action.MonitorStableKey, StringComparison.OrdinalIgnoreCase));
        string destination = stable?.Label ?? (action.MonitorIndex is int index
            ? monitors.FirstOrDefault(m => m.Item.Monitor.Index == index)?.Label ?? $"Monitor index {index}" : action.Monitor);
        return $"{destination} • {placement}";
    }

    public string LayoutId { get; }

    public string RuleId { get; }

    public string DisplayName { get; }

    public string Details { get; }

    public bool IsEnabled { get; }
    public string Name { get; }
    public string Condition { get; }
    public string Placement { get; }
    public bool LayoutEnabled { get; }
    public string ToggleLabel => (IsEnabled ? "Disable " : "Enable ") + Name;
    public Microsoft.UI.Xaml.HorizontalAlignment ThumbPosition => IsEnabled
        ? Microsoft.UI.Xaml.HorizontalAlignment.Right : Microsoft.UI.Xaml.HorizontalAlignment.Left;
    public Microsoft.UI.Xaml.Media.Brush StateColor => new Microsoft.UI.Xaml.Media.SolidColorBrush(
        IsEnabled ? Microsoft.UI.ColorHelper.FromArgb(255, 0, 94, 166) : Microsoft.UI.Colors.DimGray);
}
