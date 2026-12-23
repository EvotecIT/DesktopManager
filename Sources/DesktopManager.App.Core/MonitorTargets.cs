namespace DesktopManager.App.Core;

/// <summary>
/// Monitor target identifiers used by window-management hotkey actions.
/// </summary>
public static class MonitorTargets {
    /// <summary>The monitor that currently contains the target window.</summary>
    public const string Current = "Current";

    /// <summary>The configured top-left monitor.</summary>
    public const string TopLeft = "TopLeft";

    /// <summary>The configured top-right monitor.</summary>
    public const string TopRight = "TopRight";

    /// <summary>The configured bottom-left monitor.</summary>
    public const string BottomLeft = "BottomLeft";

    /// <summary>The configured bottom-right monitor.</summary>
    public const string BottomRight = "BottomRight";

    /// <summary>The monitor after the one that contains the target window.</summary>
    public const string Next = "Next";

    /// <summary>The monitor before the one that contains the target window.</summary>
    public const string Previous = "Previous";

    /// <summary>Finds the monitor target that a profile value names.</summary>
    /// <param name="value">Profile value, in any casing.</param>
    /// <param name="target">The matching monitor target.</param>
    /// <returns><c>true</c> when the value is a supported monitor target.</returns>
    public static bool TryParse(string? value, out global::DesktopManager.WindowMonitorTargetKind target) {
        return ProfileNames.TryParse(value, out target);
    }
}
