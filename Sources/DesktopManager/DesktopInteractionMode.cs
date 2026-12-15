namespace DesktopManager;

/// <summary>Permitted interaction with a desktop target.</summary>
public enum DesktopInteractionMode {
    /// <summary>Resolve and check the target without sending input.</summary>
    Preview,
    /// <summary>Use only control-directed operations, without activation or physical input.</summary>
    Background,
    /// <summary>Permit foreground input only for an already active window.</summary>
    Foreground
}
