using DesktopManager.App.Core;

namespace DesktopManager.App;

/// <summary>One choice for where a hotkey or rule sends a window.</summary>
internal sealed record MonitorOption(string Label, string Target, int? Index = null, string? StableKey = null) {
    public override string ToString() => Label;

    internal static List<MonitorOption> Create(IReadOnlyList<DisplayTile> displays, bool relative) {
        var options = new List<MonitorOption> { new("The display the window is on", MonitorTargets.Current) };
        if (relative) {
            options.Add(new("Next display", MonitorTargets.Next));
            options.Add(new("Previous display", MonitorTargets.Previous));
        }
        options.Add(new("Whichever display is top left", MonitorTargets.TopLeft));
        options.Add(new("Whichever display is top right", MonitorTargets.TopRight));
        options.Add(new("Whichever display is bottom left", MonitorTargets.BottomLeft));
        options.Add(new("Whichever display is bottom right", MonitorTargets.BottomRight));
        foreach (var tile in displays) {
            options.Add(new($"Display {tile.Number} · {tile.Label} · {tile.Resolution}", MonitorTargets.Current,
                tile.Item.Monitor.Index, tile.Item.Identity.StableKey));
        }
        return options;
    }

    internal static MonitorOption Find(List<MonitorOption> options, WindowHotkeyActionDefinition action) {
        static bool Same(string? left, string? right) => string.Equals(left, right, StringComparison.OrdinalIgnoreCase);
        bool named = string.IsNullOrWhiteSpace(action.MonitorStableKey) && action.MonitorIndex == null;
        var found = named ? options.FirstOrDefault(option => option.Index == null && Same(option.Target, action.Monitor))
            : !string.IsNullOrWhiteSpace(action.MonitorStableKey)
                ? options.FirstOrDefault(option => Same(option.StableKey, action.MonitorStableKey))
                : options.FirstOrDefault(option => option.Index == action.MonitorIndex);
        if (found == null) {
            // Keep the saved choice selectable, so saving another field does not silently redirect the window.
            found = new(named ? ActionText.Words(action.Monitor ?? "Unknown display") : "Saved display (not connected)", action.Monitor ?? "", action.MonitorIndex, action.MonitorStableKey);
            options.Add(found);
        }
        return found;
    }
}
