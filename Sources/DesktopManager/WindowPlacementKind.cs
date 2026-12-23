namespace DesktopManager;

/// <summary>
/// Identifies the placement to apply to a desktop window.
/// </summary>
public enum WindowPlacementKind {
    /// <summary>Restore the target window without changing its geometry.</summary>
    Restore,

    /// <summary>Maximize the target window, optionally after moving it to a target monitor.</summary>
    Maximize,

    /// <summary>Place the target window in the left half of the target monitor.</summary>
    LeftHalf,

    /// <summary>Place the target window in the right half of the target monitor.</summary>
    RightHalf,

    /// <summary>Move and resize the target window to the exact rectangle in the request.</summary>
    ExactRectangle,

    /// <summary>Place the target window in the top half of the target monitor.</summary>
    TopHalf,

    /// <summary>Place the target window in the bottom half of the target monitor.</summary>
    BottomHalf,

    /// <summary>Place the target window in the top-left quarter of the target monitor.</summary>
    TopLeft,

    /// <summary>Place the target window in the top-right quarter of the target monitor.</summary>
    TopRight,

    /// <summary>Place the target window in the bottom-left quarter of the target monitor.</summary>
    BottomLeft,

    /// <summary>Place the target window in the bottom-right quarter of the target monitor.</summary>
    BottomRight,

    /// <summary>Center the target window on the target monitor, keeping its size when it fits.</summary>
    Center
}
