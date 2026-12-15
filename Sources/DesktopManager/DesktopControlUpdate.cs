using System;
using System.Collections.Generic;

namespace DesktopManager;

/// <summary>One read-only control resolution, change or terminal status.</summary>
public sealed class DesktopControlUpdate {
    internal DesktopControlUpdate(string kind, long elapsed, DesktopControlSnapshot? state = null,
        IReadOnlyList<string>? changes = null, string? reason = null) {
        Kind = kind;
        ElapsedMilliseconds = elapsed;
        State = state;
        ChangedProperties = changes ?? Array.Empty<string>();
        Reason = reason;
    }

    /// <summary>Resolved, changed, completed, cancelled or unavailable, in lowercase.</summary>
    public string Kind { get; }
    /// <summary>Reason the watch ended or resolution failed.</summary>
    public string? Reason { get; }
    /// <summary>Time from the beginning of resolution.</summary>
    public long ElapsedMilliseconds { get; }
    /// <summary>State for a resolved or changed sample. Terminal records have no state.</summary>
    public DesktopControlSnapshot? State { get; }
    /// <summary>Names of fields that changed since the preceding sample. Text changes reveal no content.</summary>
    public IReadOnlyList<string> ChangedProperties { get; }
}
