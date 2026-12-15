namespace DesktopManager;

/// <summary>Interaction policy for an observed screenshot point.</summary>
public enum WindowClickMode {
    /// <summary>Resolve and check the target without moving the pointer or sending input.</summary>
    Preview,
    /// <summary>Prohibit physical input. Raw points require foreground interaction.</summary>
    Background,
    /// <summary>Allow physical input only on the already foreground window.</summary>
    Foreground
}

/// <summary>Result of one guarded point request. Dispatch does not prove the application's response.</summary>
public sealed class WindowClickResult {
    /// <summary>Whether the preview passed or the full click was dispatched.</summary>
    public bool Success => Outcome == "preview" || Outcome == "dispatched";
    /// <summary>False for no click, true for complete dispatch, null when uncertain.</summary>
    public bool? Applied => Outcome == "outcome-unknown" ? null : Outcome == "dispatched";
    /// <summary>Preview, rejected, unsupported, interrupted, dispatched or outcome-unknown.</summary>
    public string Outcome { get; internal set; } = "rejected";
    /// <summary>Machine-readable reason when the click could not be completed.</summary>
    public string? Reason { get; internal set; }
    /// <summary>Whether the pointer was positioned before the click attempt.</summary>
    public bool PointerPositioned { get; internal set; }
    /// <summary>Resolved horizontal screen position in physical pixels.</summary>
    public int? ScreenX { get; internal set; }
    /// <summary>Resolved vertical screen position in physical pixels.</summary>
    public int? ScreenY { get; internal set; }
    /// <summary>Elapsed validation time, including recapture.</summary>
    public long ValidationMilliseconds { get; internal set; }
    /// <summary>Elapsed input time.</summary>
    public long DispatchMilliseconds { get; internal set; }

    internal WindowClickResult Reject(string reason, string outcome = "rejected") {
        Reason = reason;
        Outcome = outcome;
        return this;
    }
}
