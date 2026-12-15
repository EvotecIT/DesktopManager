namespace DesktopManager;

/// <summary>Dispatch and verification evidence without the action payload or observed control text.</summary>
public sealed class DesktopControlActionResult {
    /// <summary>True for a successful preview or verified action.</summary>
    public bool Success => Outcome == "preview" || Verified;
    /// <summary>True when the provider accepted the action, null when delivery is uncertain.</summary>
    public bool? Applied { get; internal set; } = false;
    /// <summary>True after a fresh match following dispatch. Compound conditions require two consecutive matching samples. Providers may read their properties separately.</summary>
    public bool Verified => Outcome == "verified";
    /// <summary>Whether the requested result already matched during preflight or at the last check before delivery.</summary>
    public bool MatchedBefore { get; internal set; }
    /// <summary>Preview, rejected, unsupported, interrupted, outcome-unknown, verification-failed or verified.</summary>
    public string Outcome { get; internal set; } = "rejected";
    /// <summary>Machine-readable reason when the request did not complete.</summary>
    public string? Reason { get; internal set; }
    /// <summary>Specific foreground or input condition that stopped delivery, when available.</summary>
    public string? InterruptionReason { get; internal set; }
    /// <summary>One or more modifier releases could not be confirmed after a key sequence was interrupted.</summary>
    public bool ModifierReleaseFailed { get; internal set; }
    /// <summary>Whether direct control interaction is supported.</summary>
    public bool SupportsBackground { get; internal set; }
    /// <summary>Time taken to resolve and validate the request.</summary>
    public long ValidationMilliseconds { get; internal set; }
    /// <summary>Time spent in the action provider.</summary>
    public long DispatchMilliseconds { get; internal set; }
    /// <summary>Time spent waiting for evidence.</summary>
    public long VerificationMilliseconds { get; internal set; }
    /// <summary>Source of successful verification.</summary>
    public string? VerificationSource { get; internal set; }

    internal DesktopControlActionResult Finish(string outcome, string? reason = null) {
        Outcome = outcome;
        Reason = reason;
        if (outcome == "outcome-unknown") {
            Applied = null;
        }
        return this;
    }
}
