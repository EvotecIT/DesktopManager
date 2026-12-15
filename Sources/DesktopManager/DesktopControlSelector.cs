using System;

namespace DesktopManager;

/// <summary>Identifies one child control by its native handle or unique, exact UI Automation ID in one window.</summary>
public sealed class DesktopControlSelector {
    /// <summary>Creates a selector. Specify exactly one of controlHandle or automationId.</summary>
    public DesktopControlSelector(IntPtr windowHandle, IntPtr controlHandle = default, string? automationId = null) {
        WindowHandle = windowHandle;
        ControlHandle = controlHandle;
        AutomationId = automationId;
    }

    /// <summary>Native top-level window handle.</summary>
    public IntPtr WindowHandle { get; }
    /// <summary>Native child handle, or zero when using an automation ID.</summary>
    public IntPtr ControlHandle { get; }
    /// <summary>Exact UI Automation identifier, compared case sensitively.</summary>
    public string? AutomationId { get; }

    internal bool IsValid => WindowHandle != IntPtr.Zero && ValidSelector(ControlHandle, AutomationId);

    internal static bool ValidSelector(IntPtr handle, string? id) =>
        id == null ? handle != IntPtr.Zero : handle == IntPtr.Zero && !string.IsNullOrWhiteSpace(id) &&
            id.IndexOfAny(new[] { '*', '?', '\0' }) < 0;
}
