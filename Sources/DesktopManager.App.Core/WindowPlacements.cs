namespace DesktopManager.App.Core;

/// <summary>
/// Placement identifiers used by window-management hotkey actions.
/// </summary>
public static class WindowPlacements {
    /// <summary>Maximize the target window.</summary>
    public const string Maximize = "Maximize";

    /// <summary>Place the target window in the left half of the target monitor.</summary>
    public const string LeftHalf = "LeftHalf";

    /// <summary>Place the target window in the right half of the target monitor.</summary>
    public const string RightHalf = "RightHalf";

    /// <summary>Place the target window in the top half of the target monitor.</summary>
    public const string TopHalf = "TopHalf";

    /// <summary>Place the target window in the bottom half of the target monitor.</summary>
    public const string BottomHalf = "BottomHalf";

    /// <summary>Place the target window in the top-left quarter of the target monitor.</summary>
    public const string TopLeft = "TopLeft";

    /// <summary>Place the target window in the top-right quarter of the target monitor.</summary>
    public const string TopRight = "TopRight";

    /// <summary>Place the target window in the bottom-left quarter of the target monitor.</summary>
    public const string BottomLeft = "BottomLeft";

    /// <summary>Place the target window in the bottom-right quarter of the target monitor.</summary>
    public const string BottomRight = "BottomRight";

    /// <summary>Center the target window on the target monitor and keep its size.</summary>
    public const string Center = "Center";

    /// <summary>Restore the target window without changing monitor placement.</summary>
    public const string Restore = "Restore";

    /// <summary>Move the target window to a fixed rectangle.</summary>
    public const string ExactRectangle = "ExactRectangle";

    /// <summary>Finds the placement that a profile value names.</summary>
    /// <param name="value">Profile value, in any casing.</param>
    /// <param name="placement">The matching placement.</param>
    /// <returns><c>true</c> when the value is a supported placement.</returns>
    public static bool TryParse(string? value, out global::DesktopManager.WindowPlacementKind placement) {
        return ProfileNames.TryParse(value, out placement);
    }
}
