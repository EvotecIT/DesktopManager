namespace DesktopManager;

/// <summary>Point-in-time foreground readiness for one window. Confers no permission to send input.</summary>
public sealed class DesktopInteractionReadiness {
    internal DesktopInteractionReadiness(string? reason) {
        Reason = reason;
    }

    /// <summary>Whether the foreground and input checks passed during this sample.</summary>
    public bool Ready => Reason == null;

    /// <summary>First observed blocker, or null if the checks passed.</summary>
    public string? Reason { get; }

    /// <summary>How to proceed without taking focus from the current user.</summary>
    public string Recommendation => Reason switch {
        null => "Use a fresh preview and keep the foreground checks enabled.",
        "invalid-handle" or "window-unavailable" => "Select a current top-level window handle.",
        "process-blocked" => "Select a window owned by an allowed process.",
        "window-hidden" => "Wait for the window to be visible and restored.",
        "window-disabled" => "Check for an open dialog before using this window.",
        "foreground-required" => "Wait for the user to activate the window or preview a direct background control action.",
        "menu-active" => "Wait for the menu to close.",
        "window-moving" => "Wait for the move or resize to finish.",
        "pointer-captured" or "button-held" => "Wait for the pointer gesture to finish.",
        "modifier-held" or "escape-held" => "Wait for the user to release the keys.",
        "user-input" => "Wait for the user to finish and take a fresh observation.",
        _ => "Check that the interactive desktop is available before trying again."
    };
}
